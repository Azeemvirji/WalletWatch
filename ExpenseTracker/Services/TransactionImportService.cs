using System.Globalization;
using System.Text.RegularExpressions;
using CsvHelper;
using ExpenseTracker.Models;
using ExpenseTracker.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Services
{
    public class TransactionImportService : ITransactionImportService
    {
        private const int MaxNoteLength = 75;
        private const int DuplicateDayWindow = 2;

        private static readonly string[] DateHeaders =
            { "Date", "Transaction Date", "Trans. Date", "Trans Date", "Post Date", "Posting Date" };

        private static readonly string[] MerchantHeaders =
            { "Merchant", "Merchant Name", "Payee", "Name" };

        private static readonly string[] DescriptionHeaders =
            { "Description", "Memo", "Notes", "Details" };

        private static readonly string[] AmountHeaders =
            { "Amount", "Transaction Amount" };

        private static readonly string[] DebitHeaders = { "Debit", "Withdrawal" };
        private static readonly string[] CreditHeaders = { "Credit", "Deposit" };
        private static readonly string[] TypeHeaders = { "Type", "Transaction Type" };
        private static readonly string[] StatusHeaders = { "Status" };

        private static readonly string[] PaymentKeywords =
            { "payment thank you", "autopay", "automatic payment", "online payment", "credit card payment" };

        private readonly ApplicationDbContext _context;

        public TransactionImportService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<ImportTransactionsViewModel> ParseAndPreviewAsync(
            Stream csvStream,
            string fileName,
            Guid userId,
            bool isAdmin,
            bool flipSigns = false)
        {
            var result = new ImportTransactionsViewModel
            {
                FileName = fileName,
                FlipSigns = flipSigns
            };

            var availableCategories = await GetAccessibleCategoriesAsync(userId, isAdmin);
            result.AvailableCategories = availableCategories;

            var parsedRows = ParseCsvRows(csvStream, flipSigns, result.ParseWarnings);
            if (!parsedRows.Any())
            {
                return result;
            }

            // Load existing transactions within the date window for duplicate detection
            var minDate = parsedRows.Min(r => r.Date).Date.AddDays(-DuplicateDayWindow);
            var maxDate = parsedRows.Max(r => r.Date).Date.AddDays(DuplicateDayWindow);

            var nearbyExisting = await _context.Transactions
                .Where(t => t.UserId == userId && t.Date >= minDate && t.Date <= maxDate)
                .ToListAsync();

            // Load historical transactions for auto-categorization
            var accessibleCategoryIds = availableCategories.Select(c => c.CategoryId).ToHashSet();
            var pastTransactions = await _context.Transactions
                .Where(t => t.UserId == userId && accessibleCategoryIds.Contains(t.CategoryId))
                .OrderByDescending(t => t.Date)
                .Select(t => new PastTransactionEntry(t.Name, t.Note, t.CategoryId))
                .ToListAsync();

            var categoryLookup = BuildCategorySuggestionLookup(pastTransactions, p => p.Name, minLength: 1);
            var noteLookup = BuildCategorySuggestionLookup(pastTransactions, p => p.Note, minLength: 6);

            foreach (var row in parsedRows)
            {
                ApplyDuplicateCheck(row, nearbyExisting);
                ApplyCategorySuggestion(row, categoryLookup, noteLookup);

                row.Selected = !row.IsPayment
                    && !row.IsPending
                    && row.DuplicateStatus == DuplicateStatus.None;
            }

            result.Rows = parsedRows;
            return result;
        }

        public async Task<int> ImportTransactionsAsync(
            IEnumerable<ImportTransactionRowViewModel> rows,
            Guid userId,
            bool isAdmin)
        {
            var accessibleCategoryIds = (await GetAccessibleCategoriesAsync(userId, isAdmin))
                .Select(c => c.CategoryId)
                .ToHashSet();

            var transactionsToAdd = new List<Transaction>();

            foreach (var row in rows)
            {
                if (!row.Selected)
                {
                    continue;
                }

                var trimmedName = row.Name?.Trim();
                if (string.IsNullOrWhiteSpace(trimmedName) || !accessibleCategoryIds.Contains(row.CategoryId))
                {
                    continue;
                }

                var note = string.IsNullOrWhiteSpace(row.Note)
                    ? null
                    : Truncate(row.Note.Trim(), MaxNoteLength);

                transactionsToAdd.Add(new Transaction
                {
                    UserId = userId,
                    Name = trimmedName,
                    CategoryId = row.CategoryId,
                    Amount = row.Amount,
                    Note = note,
                    Date = row.Date.Date
                });
            }

            if (!transactionsToAdd.Any())
            {
                return 0;
            }

            _context.Transactions.AddRange(transactionsToAdd);
            await _context.SaveChangesAsync();
            return transactionsToAdd.Count;
        }

        private async Task<List<Category>> GetAccessibleCategoriesAsync(Guid userId, bool isAdmin)
        {
            return await _context.Categories
                .Where(c => c.UserId == userId || (isAdmin && c.UserId == Guid.Empty))
                .OrderBy(c => c.Type)
                .ThenBy(c => c.Title)
                .ToListAsync();
        }

        private static List<ImportTransactionRowViewModel> ParseCsvRows(
            Stream csvStream,
            bool flipSigns,
            List<string> warnings)
        {
            var rows = new List<ImportTransactionRowViewModel>();

            var options = new CsvReaderOptions
            {
                HasHeader = true,
                TrimWhitespace = true,
                SkipEmptyLines = true
            };

            using var csv = CsvReader.Create(csvStream, options, leaveOpen: true);

            csv.ReadHeader();
            var headers = csv.Headers?.ToArray();
            if (headers == null || headers.Length == 0)
            {
                warnings.Add("The uploaded CSV file is empty or missing a header row.");
                return rows;
            }
            var dateHeader = FindHeader(headers, DateHeaders);
            var merchantHeader = FindHeader(headers, MerchantHeaders);
            var descriptionHeader = FindHeader(headers, DescriptionHeaders);
            var amountHeader = FindHeader(headers, AmountHeaders);
            var debitHeader = FindHeader(headers, DebitHeaders);
            var creditHeader = FindHeader(headers, CreditHeaders);
            var typeHeader = FindHeader(headers, TypeHeaders);
            var statusHeader = FindHeader(headers, StatusHeaders);

            if (dateHeader == null)
            {
                warnings.Add("Could not find a Date column in the CSV header.");
                return rows;
            }

            if (merchantHeader == null && descriptionHeader == null)
            {
                warnings.Add("Could not find a Merchant or Description column in the CSV header.");
                return rows;
            }

            if (amountHeader == null && debitHeader == null && creditHeader == null)
            {
                warnings.Add("Could not find an Amount (or Debit/Credit) column in the CSV header.");
                return rows;
            }

            int rowNumber = 1;
            while (csv.Read())
            {
                rowNumber++;

                var rawDate = csv.GetStringOrNull(dateHeader);
                if (!TryParseDate(rawDate, out var parsedDate))
                {
                    warnings.Add($"Row {rowNumber}: Skipped (invalid date '{rawDate}').");
                    continue;
                }

                if (!TryParseAmount(csv, amountHeader, debitHeader, creditHeader, out var parsedAmount))
                {
                    warnings.Add($"Row {rowNumber}: Skipped (invalid amount).");
                    continue;
                }

                if (flipSigns)
                {
                    parsedAmount = -parsedAmount;
                }

                var merchant = merchantHeader != null ? csv.GetStringOrNull(merchantHeader)?.Trim() : null;
                var description = descriptionHeader != null ? csv.GetStringOrNull(descriptionHeader)?.Trim() : null;

                var name = !string.IsNullOrWhiteSpace(merchant) ? merchant : description ?? string.Empty;
                var note = (!string.IsNullOrWhiteSpace(merchant) && !string.IsNullOrWhiteSpace(description)
                    && !string.Equals(merchant, description, StringComparison.OrdinalIgnoreCase))
                    ? Truncate(description, MaxNoteLength)
                    : null;

                if (string.IsNullOrWhiteSpace(name))
                {
                    warnings.Add($"Row {rowNumber}: Skipped (missing merchant/description).");
                    continue;
                }

                var csvType = typeHeader != null ? csv.GetStringOrNull(typeHeader)?.Trim() : null;
                var csvStatus = statusHeader != null ? csv.GetStringOrNull(statusHeader)?.Trim() : null;

                var isPending = !string.IsNullOrWhiteSpace(csvStatus)
                    && csvStatus.Contains("pending", StringComparison.OrdinalIgnoreCase);

                var isPayment = IsPaymentRow(csvType, name, note);

                rows.Add(new ImportTransactionRowViewModel
                {
                    RowNumber = rowNumber,
                    Date = parsedDate.Date,
                    Name = name,
                    Amount = (float)Math.Round(parsedAmount, 2),
                    Note = note,
                    CsvType = csvType,
                    CsvStatus = csvStatus,
                    IsPending = isPending,
                    IsPayment = isPayment
                });
            }

            return rows;
        }

        private static string? FindHeader(string[] headers, string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                var match = headers.FirstOrDefault(h =>
                    string.Equals(h.Trim(), candidate, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static bool TryParseDate(string? rawDate, out DateTime date)
        {
            if (string.IsNullOrWhiteSpace(rawDate))
            {
                date = default;
                return false;
            }

            return DateTime.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                || DateTime.TryParse(rawDate, CultureInfo.CurrentCulture, DateTimeStyles.None, out date);
        }

        private static bool TryParseAmount(
            CsvReader csv,
            string? amountHeader,
            string? debitHeader,
            string? creditHeader,
            out float amount)
        {
            if (amountHeader != null)
            {
                return TryParseMoneyString(csv.GetStringOrNull(amountHeader), out amount);
            }

            float debit = 0;
            var hasDebit = debitHeader != null && TryParseMoneyString(csv.GetStringOrNull(debitHeader), out debit) && debit != 0;
            float credit = 0;
            var hasCredit = creditHeader != null && TryParseMoneyString(csv.GetStringOrNull(creditHeader), out credit) && credit != 0;

            if (hasDebit)
            {
                amount = Math.Abs(debit);
                return true;
            }

            if (hasCredit)
            {
                amount = -Math.Abs(credit);
                return true;
            }

            amount = 0;
            return false;
        }

        private static bool TryParseMoneyString(string? raw, out float amount)
        {
            amount = 0;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var cleaned = raw.Trim();
            bool negativeParens = cleaned.StartsWith('(') && cleaned.EndsWith(')');
            cleaned = cleaned.Trim('(', ')').Replace("$", "").Replace(",", "").Trim();

            if (!float.TryParse(cleaned, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out amount))
            {
                return false;
            }

            if (negativeParens && amount > 0)
            {
                amount = -amount;
            }

            return true;
        }

        private static bool IsPaymentRow(string? csvType, string name, string? note)
        {
            if (!string.IsNullOrWhiteSpace(csvType)
                && csvType.Contains("payment", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var combined = $"{name} {note}".ToLowerInvariant();
            return PaymentKeywords.Any(k => combined.Contains(k));
        }

        private static void ApplyDuplicateCheck(
            ImportTransactionRowViewModel row,
            List<Transaction> existingTransactions)
        {
            // First look for an exact match (same date + same amount + similar name)
            var exactMatch = existingTransactions.FirstOrDefault(e =>
                e.Date.Date == row.Date.Date
                && Math.Abs(e.Amount - row.Amount) < 0.01f
                && NamesLookSimilar(e.Name, row.Name, row.Note));

            if (exactMatch != null)
            {
                row.DuplicateStatus = DuplicateStatus.ExactDuplicate;
                row.DuplicateReason = $"Exact match: {exactMatch.Name} ({exactMatch.Amount:C2} on {exactMatch.Date:MMM d, yyyy})";
                return;
            }

            // Second, look for a possible match (same amount within +/- 2 days, even if name differs)
            var possibleMatch = existingTransactions
                .Where(e =>
                    Math.Abs(e.Amount - row.Amount) < 0.01f
                    && Math.Abs((e.Date.Date - row.Date.Date).TotalDays) <= DuplicateDayWindow)
                .OrderBy(e => Math.Abs((e.Date.Date - row.Date.Date).TotalDays))
                .FirstOrDefault();

            if (possibleMatch != null)
            {
                row.DuplicateStatus = DuplicateStatus.PossibleDuplicate;
                row.DuplicateReason = $"Possible match: {possibleMatch.Name} ({possibleMatch.Amount:C2} on {possibleMatch.Date:MMM d, yyyy})";
                return;
            }

            // Third, look for same date + similar name but a different amount (catches penny typos or updated tips)
            var amountMismatch = existingTransactions
                .Where(e =>
                    e.Date.Date == row.Date.Date
                    && NamesLookSimilar(e.Name, row.Name, row.Note))
                .OrderBy(e => Math.Abs(e.Amount - row.Amount))
                .FirstOrDefault();

            if (amountMismatch != null)
            {
                row.DuplicateStatus = DuplicateStatus.AmountMismatch;
                row.DuplicateReason = $"Amount differs: {amountMismatch.Name} ({amountMismatch.Amount:C2} on {amountMismatch.Date:MMM d, yyyy})";
            }
        }

        private static bool NamesLookSimilar(string existingName, string csvName, string? csvNote)
        {
            var normExisting = NormalizeForMatching(existingName);
            var normCsv = NormalizeForMatching(csvName);

            if (string.IsNullOrEmpty(normExisting) || string.IsNullOrEmpty(normCsv))
            {
                return false;
            }

            if (normExisting == normCsv)
            {
                return true;
            }

            if (normExisting.Length >= 3 && normCsv.Length >= 3
                && (normExisting.Contains(normCsv) || normCsv.Contains(normExisting)))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(csvNote))
            {
                var normNote = NormalizeForMatching(csvNote);
                if (normExisting.Length >= 3 && normNote.Contains(normExisting))
                {
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<string, (int CategoryId, string SampleName)> BuildCategorySuggestionLookup(
            List<PastTransactionEntry> pastTransactions,
            Func<PastTransactionEntry, string?> keySelector,
            int minLength)
        {
            var lookup = new Dictionary<string, (int CategoryId, string SampleName)>();

            var grouped = pastTransactions
                .Select(p => new { Normalized = NormalizeForMatching(keySelector(p)), p.Name, p.CategoryId })
                .Where(x => x.Normalized.Length >= minLength)
                .GroupBy(x => x.Normalized);

            foreach (var group in grouped)
            {
                // Pick the most frequently used CategoryId for this key (pastTransactions is already newest-first for ties)
                var best = group
                    .GroupBy(x => x.CategoryId)
                    .OrderByDescending(g => g.Count())
                    .First();

                lookup[group.Key] = (best.Key, best.First().Name);
            }

            return lookup;
        }

        private static void ApplyCategorySuggestion(
            ImportTransactionRowViewModel row,
            Dictionary<string, (int CategoryId, string SampleName)> nameLookup,
            Dictionary<string, (int CategoryId, string SampleName)> noteLookup)
        {
            if (nameLookup.Count == 0 && noteLookup.Count == 0)
            {
                return;
            }

            var normName = NormalizeForMatching(row.Name);
            var normNote = NormalizeForMatching(row.Note);

            // 1. Exact normalized Name match
            if (!string.IsNullOrEmpty(normName) && nameLookup.TryGetValue(normName, out var exactName))
            {
                row.CategoryId = exactName.CategoryId;
                row.SuggestedCategoryReason = $"Matched past: {exactName.SampleName}";
                return;
            }

            // 2. Exact normalized Note match (preserves auto-matching even if user renamed merchant previously)
            if (normNote.Length >= 6 && noteLookup.TryGetValue(normNote, out var exactNote))
            {
                row.CategoryId = exactNote.CategoryId;
                row.SuggestedCategoryReason = $"Matched past note ({exactNote.SampleName})";
                return;
            }

            // 3. Partial Name match (prefer longest matching merchant name, minimum 4 chars)
            if (!string.IsNullOrEmpty(normName))
            {
                var partialNameMatch = nameLookup
                    .Where(kvp => kvp.Key.Length >= 4
                        && (normName.Contains(kvp.Key)
                            || (kvp.Key.Contains(normName) && normName.Length >= 4)
                            || (!string.IsNullOrEmpty(normNote) && normNote.Contains(kvp.Key))))
                    .OrderByDescending(kvp => kvp.Key.Length)
                    .FirstOrDefault();

                if (!string.IsNullOrEmpty(partialNameMatch.Key))
                {
                    row.CategoryId = partialNameMatch.Value.CategoryId;
                    row.SuggestedCategoryReason = $"Matched past: {partialNameMatch.Value.SampleName}";
                    return;
                }
            }

            // 4. Partial Note match (minimum 6 chars to avoid noisy short words)
            if (normNote.Length >= 6)
            {
                var partialNoteMatch = noteLookup
                    .Where(kvp => normNote.Contains(kvp.Key) || kvp.Key.Contains(normNote))
                    .OrderByDescending(kvp => kvp.Key.Length)
                    .FirstOrDefault();

                if (!string.IsNullOrEmpty(partialNoteMatch.Key))
                {
                    row.CategoryId = partialNoteMatch.Value.CategoryId;
                    row.SuggestedCategoryReason = $"Matched past note ({partialNoteMatch.Value.SampleName})";
                }
            }
        }

        private static string NormalizeForMatching(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var cleaned = Regex.Replace(value.Trim(), @"^refund:\s*", "", RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(cleaned.ToLowerInvariant(), @"[^a-z0-9]", "");
            return cleaned;
        }

        private static string Truncate(string value, int maxLength)
        {
            return value.Length <= maxLength ? value : value[..maxLength];
        }

        private sealed record PastTransactionEntry(string Name, string? Note, int CategoryId);
    }
}
