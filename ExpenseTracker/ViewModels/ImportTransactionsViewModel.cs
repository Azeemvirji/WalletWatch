using ExpenseTracker.Models;

namespace ExpenseTracker.ViewModels
{
    public enum DuplicateStatus
    {
        None = 0,
        PossibleDuplicate = 1,
        ExactDuplicate = 2,
        AmountMismatch = 3
    }

    public class ImportTransactionRowViewModel
    {
        public int RowNumber { get; set; }
        public bool Selected { get; set; } = true;
        public DateTime Date { get; set; }
        public string Name { get; set; } = string.Empty;
        public float Amount { get; set; }
        public string? Note { get; set; }
        public int CategoryId { get; set; }
        public string? SuggestedCategoryReason { get; set; }
        public string? CsvType { get; set; }
        public string? CsvStatus { get; set; }
        public bool IsPayment { get; set; }
        public bool IsPending { get; set; }
        public DuplicateStatus DuplicateStatus { get; set; } = DuplicateStatus.None;
        public string? DuplicateReason { get; set; }
    }

    public class ImportTransactionsViewModel
    {
        public bool FlipSigns { get; set; }
        public string? FileName { get; set; }
        public List<ImportTransactionRowViewModel> Rows { get; set; } = new();
        public List<string> ParseWarnings { get; set; } = new();
        public List<Category> AvailableCategories { get; set; } = new();

        public int TotalCount => Rows.Count;
        public int SelectedCount => Rows.Count(r => r.Selected);
        public int DuplicateCount => Rows.Count(r => r.DuplicateStatus != DuplicateStatus.None);
        public int AutoCategorizedCount => Rows.Count(r => r.CategoryId > 0);
        public int SkippedByRuleCount => Rows.Count(r => r.IsPayment || r.IsPending);
    }
}
