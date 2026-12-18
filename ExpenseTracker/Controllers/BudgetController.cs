using ExpenseTracker.Models;
using ExpenseTracker.Services;
using ExpenseTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Controllers
{
    [Authorize]
    public class BudgetController : BaseController
    {
        private readonly ApplicationDbContext _context;
        private readonly ITransactionService _transactionService;

        public BudgetController(ApplicationDbContext context, ITransactionService transactionService, UserManager<ApplicationUser> userManager)
            : base(userManager)
        {
            _context = context;
            _transactionService = transactionService;
        }

        public async Task<IActionResult> Index(DateTime? date)
        {
            var selectedDate = date ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            var userId = GetCurrentUserId();

            var viewModel = await GetMonthlyBudgetViewModel(userId, selectedDate);
            return View(viewModel);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateBudget([FromBody] BudgetUpdateModel model)
        {
            var userId = GetCurrentUserId();
            var budget = await _context.Budgets
                .FirstOrDefaultAsync(b => b.CategoryId == model.CategoryId && b.Month == model.Month && b.Year == model.Year && b.UserId == userId);

            if (budget == null)
            {
                var isAdmin = await UserIsAdmin();
                var category = await GetAccessibleExpenseCategories(userId, isAdmin)
                    .FirstOrDefaultAsync(c => c.CategoryId == model.CategoryId);

                if (category == null)
                {
                    return NotFound();
                }

                budget = new Budget
                {
                    CategoryId = model.CategoryId,
                    Month = model.Month,
                    Year = model.Year,
                    UserId = userId
                };
                _context.Budgets.Add(budget);
            }

            budget.TargetPercentage = model.TargetPercentage;

            await _context.SaveChangesAsync();
            return Ok();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddCategory([FromBody] AddCategoryModel model)
        {
            var userId = GetCurrentUserId();
            var isAdmin = await UserIsAdmin();
            var category = await GetAccessibleExpenseCategories(userId, isAdmin)
                .FirstOrDefaultAsync(c => c.CategoryId == model.CategoryId);

            if (category == null)
            {
                return NotFound();
            }

            var existingBudget = await _context.Budgets
                .FirstOrDefaultAsync(b => b.CategoryId == model.CategoryId && b.Month == model.Month && b.Year == model.Year && b.UserId == userId);

            if (existingBudget == null)
            {
                _context.Budgets.Add(new Budget
                {
                    CategoryId = model.CategoryId,
                    Month = model.Month,
                    Year = model.Year,
                    UserId = userId,
                    TargetPercentage = category.DefaultTargetPercentage ?? 0
                });
                await _context.SaveChangesAsync();
            }

            return Ok();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBudget([FromBody] DeleteBudgetModel model)
        {
            var userId = GetCurrentUserId();
            var budget = await _context.Budgets
                .FirstOrDefaultAsync(b => b.CategoryId == model.CategoryId && b.Month == model.Month && b.Year == model.Year && b.UserId == userId);

            if (budget != null)
            {
                _context.Budgets.Remove(budget);
                await _context.SaveChangesAsync();
            }

            return Ok();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateExpectedIncome([FromBody] IncomeUpdateModel model)
        {
            var userId = GetCurrentUserId();
            var plan = await _context.MonthlyPlans
                .FirstOrDefaultAsync(p => p.Month == model.Month && p.Year == model.Year && p.UserId == userId);

            if (plan == null)
            {
                plan = new MonthlyPlan
                {
                    Month = model.Month,
                    Year = model.Year,
                    UserId = userId
                };
                _context.MonthlyPlans.Add(plan);
            }

            plan.ExpectedIncome = model.ExpectedIncome;

            await _context.SaveChangesAsync();
            return Ok();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UseDefaults(int month, int year)
        {
            var userId = GetCurrentUserId();
            var isAdmin = await UserIsAdmin();
            var categories = await GetAccessibleExpenseCategories(userId, isAdmin)
                .Where(c => c.DefaultTargetPercentage != null)
                .ToListAsync();

            foreach (var category in categories)
            {
                var existingBudget = await _context.Budgets
                    .FirstOrDefaultAsync(b => b.CategoryId == category.CategoryId && b.Month == month && b.Year == year && b.UserId == userId);

                if (existingBudget == null)
                {
                    _context.Budgets.Add(new Budget
                    {
                        CategoryId = category.CategoryId,
                        Month = month,
                        Year = year,
                        UserId = userId,
                        TargetPercentage = category.DefaultTargetPercentage
                    });
                }
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index), new { date = new DateTime(year, month, 1) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CopyPreviousMonth(int month, int year)
        {
            var userId = GetCurrentUserId();
            var targetDate = new DateTime(year, month, 1);
            var prevDate = targetDate.AddMonths(-1);

            // Get source budgets from previous month
            var sourceBudgets = await _context.Budgets
                .Where(b => b.UserId == userId && b.Month == prevDate.Month && b.Year == prevDate.Year)
                .ToListAsync();

            if (!sourceBudgets.Any())
            {
                // Optionally handle case where no previous month exists
                return RedirectToAction(nameof(Index), new { date = targetDate });
            }

            foreach (var source in sourceBudgets)
            {
                var existing = await _context.Budgets
                    .FirstOrDefaultAsync(b => b.CategoryId == source.CategoryId && b.Month == month && b.Year == year && b.UserId == userId);

                if (existing == null)
                {
                    _context.Budgets.Add(new Budget
                    {
                        CategoryId = source.CategoryId,
                        Month = month,
                        Year = year,
                        UserId = userId,
                        TargetPercentage = source.TargetPercentage
                    });
                }
            }

            // Also copy the Expected Income from MonthlyPlan if it exists
            var prevPlan = await _context.MonthlyPlans
                .FirstOrDefaultAsync(p => p.UserId == userId && p.Month == prevDate.Month && p.Year == prevDate.Year);
            
            if (prevPlan != null)
            {
                var targetPlan = await _context.MonthlyPlans
                    .FirstOrDefaultAsync(p => p.UserId == userId && p.Month == month && p.Year == year);
                
                if (targetPlan == null)
                {
                    _context.MonthlyPlans.Add(new MonthlyPlan
                    {
                        UserId = userId,
                        Month = month,
                        Year = year,
                        ExpectedIncome = prevPlan.ExpectedIncome
                    });
                }
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index), new { date = targetDate });
        }

        private async Task<MonthlyBudgetViewModel> GetMonthlyBudgetViewModel(Guid userId, DateTime date)
        {
            var month = date.Month;
            var year = date.Year;

            var startDate = new DateTime(year, month, 1);

            // Get Projected Income from MonthlyPlan
            var plan = await _context.MonthlyPlans
                .FirstOrDefaultAsync(p => p.UserId == userId && p.Month == month && p.Year == year);
            
            float projectedIncome = plan?.ExpectedIncome ?? 0;

            var isAdmin = await UserIsAdmin();
            var allExpenseCategories = await GetAccessibleExpenseCategories(userId, isAdmin)
                .ToListAsync();

            var budgets = await _context.Budgets
                .Where(b => b.UserId == userId && b.Month == month && b.Year == year)
                .ToListAsync();

            // Fetch actual transactions for progress bars
            var startDateMonth = new DateTime(year, month, 1);
            var endDateMonth = startDateMonth.AddMonths(1).AddDays(-1);
            var transactions = await _context.Transactions
                .Where(t => t.UserId == userId && t.Date >= startDateMonth && t.Date <= endDateMonth)
                .ToListAsync();

            var categoryBudgets = new List<BudgetViewModel>();
            var availableCategories = new List<Category>();
            float totalAllocated = 0;

            float totalAllocatedPercentage = 0;
            foreach (var category in allExpenseCategories)
            {
                var budget = budgets.FirstOrDefault(b => b.CategoryId == category.CategoryId);
                
                if (budget != null)
                {
                    float? calculatedAmount = null;
                    if (budget.TargetPercentage.HasValue)
                    {
                        calculatedAmount = projectedIncome * (budget.TargetPercentage.Value / 100);
                        totalAllocatedPercentage += budget.TargetPercentage.Value;
                    }

                    totalAllocated += calculatedAmount ?? 0;

                    float actual = transactions.Where(t => t.CategoryId == category.CategoryId).Sum(t => t.Amount);

                    categoryBudgets.Add(new BudgetViewModel
                    {
                        CategoryId = category.CategoryId,
                        CategoryTitle = category.Title,
                        CategoryIcon = category.Icon ?? "",
                        TargetPercentage = budget?.TargetPercentage,
                        CalculatedAmount = calculatedAmount,
                        ActualSpent = actual,
                        FormattedSpent = actual.ToString("C2"),
                        ProgressPercentage = (calculatedAmount > 0) ? (actual / calculatedAmount.Value) * 100 : (actual > 0 ? 100 : 0)
                    });
                }
                else
                {
                    availableCategories.Add(category);
                }
            }

            return new MonthlyBudgetViewModel
            {
                Month = month,
                Year = year,
                SelectedDate = startDate,
                TotalIncome = projectedIncome.ToString("C2"),
                TotalAllocated = totalAllocated.ToString("C2"),
                Unallocated = (projectedIncome - totalAllocated).ToString("C2"),
                AllocatedPercentage = totalAllocatedPercentage,
                UnallocatedPercentage = 100 - totalAllocatedPercentage,
                CategoryBudgets = categoryBudgets,
                AvailableCategories = availableCategories.OrderBy(c => c.Title).ToList()
            };
        }

        private IQueryable<Category> GetAccessibleExpenseCategories(Guid userId, bool isAdmin)
        {
            return _context.Categories.Where(c =>
                c.Type == TransactionType.Expense &&
                (c.UserId == userId || (isAdmin && c.UserId == Guid.Empty)));
        }
    }

    public class BudgetUpdateModel
    {
        public int CategoryId { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
        public float? TargetPercentage { get; set; }
    }

    public class AddCategoryModel
    {
        public int CategoryId { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
    }

    public class DeleteBudgetModel
    {
        public int CategoryId { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
    }

    public class IncomeUpdateModel
    {
        public int Month { get; set; }
        public int Year { get; set; }
        public float ExpectedIncome { get; set; }
    }
}
