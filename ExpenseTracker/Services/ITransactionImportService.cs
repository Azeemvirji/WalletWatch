using ExpenseTracker.ViewModels;

namespace ExpenseTracker.Services
{
    public interface ITransactionImportService
    {
        Task<ImportTransactionsViewModel> ParseAndPreviewAsync(
            Stream csvStream,
            string fileName,
            Guid userId,
            bool isAdmin,
            bool flipSigns = false);

        Task<int> ImportTransactionsAsync(
            IEnumerable<ImportTransactionRowViewModel> rows,
            Guid userId,
            bool isAdmin);
    }
}
