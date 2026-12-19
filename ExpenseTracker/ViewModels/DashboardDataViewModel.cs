using System.Collections.Generic;

namespace ExpenseTracker.ViewModels
{
    public class CategoryProgressViewModel
    {
        public int CategoryId { get; set; }
        public string CategoryTitle { get; set; } = string.Empty;
        public string CategoryIcon { get; set; } = string.Empty;
        public float AllocatedAmount { get; set; }
        public float ActualSpent { get; set; }
        public string FormattedAllocated { get; set; } = "$0.00";
        public string FormattedSpent { get; set; } = "$0.00";
        public float ProgressPercentage { get; set; } // 0 to 100+
    }

    public class CategoryTransactionItemViewModel
    {
        public int TransactionId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Note { get; set; }
        public float Amount { get; set; }
        public string FormattedAmount { get; set; } = "$0.00";
        public DateTime Date { get; set; }
        public string FormattedDate { get; set; } = string.Empty;
    }

    public class CategoryTransactionsViewModel
    {
        public int CategoryId { get; set; }
        public string CategoryTitleWithIcon { get; set; } = string.Empty;
        public string MonthLabel { get; set; } = string.Empty;
        public string FormattedTotal { get; set; } = "$0.00";
        public int TransactionCount { get; set; }
        public List<CategoryTransactionItemViewModel> Transactions { get; set; } = new();
    }

    public class DashboardDataViewModel
    {
        public string TotalIncome { get; set; } = "$0.00";
        public string TotalExpense { get; set; } = "$0.00";
        public string Balance { get; set; } = "$0.00";
        public List<object> ExpenseChartData { get; set; } = new();
        public List<object> IncomeChartData { get; set; } = new();
        
        // Budget specific properties
        public bool HasBudget { get; set; } = false;
        public string ProjectedIncome { get; set; } = "$0.00";
        public List<CategoryProgressViewModel> BudgetProgress { get; set; } = new();
    }
}
