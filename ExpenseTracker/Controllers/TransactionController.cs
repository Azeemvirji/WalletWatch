using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using ExpenseTracker.Models;
using ExpenseTracker.Services;
using ExpenseTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace ExpenseTracker.Controllers
{
    [Authorize]
    public class TransactionController : BaseController
    {
        private readonly ApplicationDbContext _context;
        private readonly ITransactionImportService _importService;

        public TransactionController(
            ApplicationDbContext context,
            ITransactionImportService importService,
            UserManager<ApplicationUser> userManager)
            : base(userManager)
        {
            _context = context;
            _importService = importService;
        }

        // GET: Transaction
        public async Task<IActionResult> Index(DateTime? startDate, DateTime? endDate, string? button)
        {
            DateTime today = DateTime.Today;
            DateTime resolvedStart = startDate ?? GetMonthStartDate(today);
            DateTime resolvedEnd = endDate ?? GetMonthEndDate(today);

            if (!string.IsNullOrEmpty(button))
            {
                if (button == DashboardFilter.ThisMonth)
                {
                    return RedirectToMonth(today);
                }
                else if (button == DashboardFilter.PrevMonth)
                {
                    var prevMonth = new DateTime(resolvedStart.Year, resolvedStart.Month, 1).AddMonths(-1);
                    return RedirectToMonth(prevMonth);
                }
                else if (button == DashboardFilter.NextMonth)
                {
                    var nextMonth = new DateTime(resolvedStart.Year, resolvedStart.Month, 1).AddMonths(1);
                    return RedirectToMonth(nextMonth);
                }
            }

            ViewData["startDate"] = resolvedStart;
            ViewData["endDate"] = resolvedEnd;
            ViewData["isCurrentMonth"] = resolvedStart.Date == GetMonthStartDate(today).Date
                && resolvedEnd.Date == GetMonthEndDate(today).Date;

            var transactions = await _context.Transactions
                .Where(t => t.UserId == GetCurrentUserId() && t.Date >= resolvedStart && t.Date <= resolvedEnd)
                .OrderByDescending(t => t.Date)
                .Include(t => t.Category)
                .ToListAsync();

            return View(transactions);
        }

        // GET: Transaction/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null || _context.Transactions == null)
            {
                return NotFound();
            }

            var transaction = await _context.Transactions
                .Include(t => t.Category)
                .FirstOrDefaultAsync(m => m.TransactionId == id && m.UserId == GetCurrentUserId());
            if (transaction == null)
            {
                return NotFound();
            }

            return View(transaction);
        }

        // GET: Transaction/AddOrEdit
        public async Task<IActionResult> AddOrEdit(int id = 0)
        {
            var userId = GetCurrentUserId();
            await PopulateCategoriesAsync();
            ViewData["CategoryId"] = new SelectList(await _context.Categories.Where(c => c.UserId == userId).ToListAsync(), "CategoryId", "CategoryId");
            
            if (id == 0)
            {
                return View(new TransactionViewModel());
            }
            else
            {
                var transaction = await _context.Transactions.FirstOrDefaultAsync(t => t.TransactionId == id && t.UserId == userId);
                if (transaction != null)
                {
                    // Map Model to ViewModel
                    var viewModel = new TransactionViewModel
                    {
                        TransactionId = transaction.TransactionId,
                        Name = transaction.Name,
                        CategoryId = transaction.CategoryId,
                        Amount = transaction.Amount,
                        Note = transaction.Note,
                        Date = transaction.Date
                    };
                    return View(viewModel);
                }
                else
                {
                    return NotFound();
                }
            }
        }

        // POST: Transaction/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddOrEdit(TransactionViewModel viewModel)
        {
            var userId = GetCurrentUserId();
            if (ModelState.IsValid)
            {
                if (viewModel.TransactionId == 0)
                {
                    // Map ViewModel to new Model
                    var transaction = new Transaction
                    {
                        UserId = userId,
                        Name = viewModel.Name,
                        CategoryId = viewModel.CategoryId,
                        Amount = viewModel.Amount,
                        Note = viewModel.Note,
                        Date = viewModel.Date
                    };
                    _context.Add(transaction);
                }
                else
                {
                    var transaction = await _context.Transactions
                        .FirstOrDefaultAsync(t => t.TransactionId == viewModel.TransactionId && t.UserId == userId);
                    
                    if (transaction != null)
                    {
                        // Map ViewModel to existing Model
                        transaction.Name = viewModel.Name;
                        transaction.CategoryId = viewModel.CategoryId;
                        transaction.Amount = viewModel.Amount;
                        transaction.Note = viewModel.Note;
                        transaction.Date = viewModel.Date;
                        
                        _context.Update(transaction);
                    }
                    else
                    {
                        return NotFound();
                    }
                }
                await _context.SaveChangesAsync();
                return RedirectToMonth(viewModel.Date);
            }
            await PopulateCategoriesAsync();
            return View(viewModel);
        }

        // POST: Transaction/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            if (_context.Transactions == null)
            {
                return Problem("Entity set 'ApplicationDbContext.Transactions'  is null.");
            }
            var transaction = await _context.Transactions.FindAsync(id);
            DateTime? deletedDate = null;
            if (transaction != null && transaction.UserId == GetCurrentUserId())
            {
                deletedDate = transaction.Date;
                _context.Transactions.Remove(transaction);
            }

            await _context.SaveChangesAsync();
            return deletedDate.HasValue ? RedirectToMonth(deletedDate.Value) : RedirectToAction(nameof(Index));
        }

        // GET: Transaction/Import
        public IActionResult Import()
        {
            return View(new ImportTransactionsViewModel());
        }

        // POST: Transaction/PreviewImport
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PreviewImport(IFormFile? csvFile, bool flipSigns = false)
        {
            if (csvFile == null || csvFile.Length == 0)
            {
                ModelState.AddModelError(string.Empty, "Please select a CSV file to upload.");
                return View("Import", new ImportTransactionsViewModel { FlipSigns = flipSigns });
            }

            const long maxFileSizeBytes = 5 * 1024 * 1024; // 5 MB
            if (csvFile.Length > maxFileSizeBytes)
            {
                ModelState.AddModelError(string.Empty, "The uploaded file is too large (maximum size is 5 MB).");
                return View("Import", new ImportTransactionsViewModel { FlipSigns = flipSigns });
            }

            var extension = Path.GetExtension(csvFile.FileName);
            if (!string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(string.Empty, "Only .csv files are supported.");
                return View("Import", new ImportTransactionsViewModel { FlipSigns = flipSigns });
            }

            var userId = GetCurrentUserId();
            var isAdmin = await UserIsAdmin();

            using var stream = csvFile.OpenReadStream();
            var viewModel = await _importService.ParseAndPreviewAsync(
                stream,
                Path.GetFileName(csvFile.FileName),
                userId,
                isAdmin,
                flipSigns);

            return View("Import", viewModel);
        }

        // POST: Transaction/ConfirmImport
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestFormLimits(ValueCountLimit = 10000)]
        public async Task<IActionResult> ConfirmImport(ImportTransactionsViewModel model)
        {
            var userId = GetCurrentUserId();
            var isAdmin = await UserIsAdmin();

            model.Rows ??= new List<ImportTransactionRowViewModel>();
            var selectedRows = model.Rows.Where(r => r.Selected).ToList();

            if (!selectedRows.Any())
            {
                ModelState.AddModelError(string.Empty, "Please select at least one transaction to import.");
                model.AvailableCategories = await GetAccessibleCategoriesForImportAsync(userId, isAdmin);
                return View("Import", model);
            }

            if (selectedRows.Any(r => r.CategoryId <= 0 || string.IsNullOrWhiteSpace(r.Name)))
            {
                ModelState.AddModelError(string.Empty, "Please choose a category and enter a name for every selected row before importing.");
                model.AvailableCategories = await GetAccessibleCategoriesForImportAsync(userId, isAdmin);
                return View("Import", model);
            }

            var importedCount = await _importService.ImportTransactionsAsync(model.Rows, userId, isAdmin);
            TempData["SuccessMessage"] = $"Successfully imported {importedCount} transaction{(importedCount == 1 ? "" : "s")}.";

            var minDate = selectedRows.Min(r => r.Date);
            var maxDate = selectedRows.Max(r => r.Date);
            if (minDate.Year == maxDate.Year && minDate.Month == maxDate.Month)
            {
                return RedirectToMonth(minDate);
            }

            return RedirectToDateRange(minDate, maxDate);
        }

        private IActionResult RedirectToMonth(DateTime date)
        {
            return RedirectToDateRange(GetMonthStartDate(date), GetMonthEndDate(date));
        }

        private IActionResult RedirectToDateRange(DateTime startDate, DateTime endDate)
        {
            return RedirectToAction(nameof(Index), new
            {
                startDate = startDate.ToString("yyyy-MM-dd"),
                endDate = endDate.ToString("yyyy-MM-dd")
            });
        }

        private async Task<List<Category>> GetAccessibleCategoriesForImportAsync(Guid userId, bool isAdmin)
        {
            return await _context.Categories
                .Where(c => c.UserId == userId || (isAdmin && c.UserId == Guid.Empty))
                .OrderBy(c => c.Type)
                .ThenBy(c => c.Title)
                .ToListAsync();
        }

        private bool TransactionExists(int id)
        {
          return (_context.Transactions?.Any(e => e.TransactionId == id)).GetValueOrDefault();
        }

        [NonAction]
        public async Task PopulateCategoriesAsync()
        {
            var userId = GetCurrentUserId();
            var isAdmin = await UserIsAdmin();

            if (isAdmin)
            {
                ViewBag.Categories = await _context.Categories.Where(c => c.UserId == userId || c.UserId == Guid.Empty).ToListAsync();
            }
            else
            {
                ViewBag.Categories = await _context.Categories.Where(c => c.UserId == userId).ToListAsync();
            }

            //Category DefaultCategory = new Category() { CategoryId = 0, Title = "Choose a Category" };
            //CategoryCollection.Insert(0, DefaultCategory);
            //ViewBag.Categories = CategoryCollection;
        }
    }
}
