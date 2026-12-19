using ExpenseTracker.ViewModels;

namespace ExpenseTracker.Services
{
    public interface ITransactionService
    {
        Task<DashboardDataViewModel> GetDashboardDataAsync(Guid userId, DateTime startDate, DateTime endDate);
        Task<CategoryTransactionsViewModel?> GetCategoryTransactionsAsync(Guid userId, bool isAdmin, int categoryId, DateTime startDate, DateTime endDate);
    }
}
