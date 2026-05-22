using System.Collections.Generic;
using ExpenseTracker.Models;

namespace ExpenseTracker.ViewModels
{
    public class BudgetViewModel
    {
        public int CategoryId { get; set; }
        public string CategoryTitle { get; set; } = string.Empty;
        public string CategoryIcon { get; set; } = string.Empty;
        public float? TargetPercentage { get; set; }
        public float? CalculatedAmount { get; set; }
        public float ActualSpent { get; set; }
        public string FormattedSpent { get; set; } = "$0.00";
        public float ProgressPercentage { get; set; }
        public int ProgressPercentageRounded { get { return (int)System.Math.Round(ProgressPercentage); } set { } }
        public float ProgressWidth { get { return ProgressPercentage > 100 ? 100 : ProgressPercentage; } set { } }
        public string ProgressCssClass { get { return ProgressPercentage > 100 ? "bg-danger" : (ProgressPercentage > 85 ? "bg-warning" : "bg-success"); } set { } }
        public string FormattedTargetPercentage { get { return TargetPercentage.HasValue ? TargetPercentage.Value.ToString("0.##") : "0"; } set { } }
    }

    public class MonthlyBudgetViewModel
    {
        public int Month { get; set; }
        public int Year { get; set; }
        public DateTime SelectedDate { get; set; }
        public string TotalIncome { get; set; } = "$0.00";
        public string TotalAllocated { get; set; } = "$0.00";
        public string Unallocated { get; set; } = "$0.00";
        public float AllocatedPercentage { get; set; }
        public float UnallocatedPercentage { get; set; }
        public List<BudgetViewModel> CategoryBudgets { get; set; } = new();
        public List<Category> AvailableCategories { get; set; } = new();
    }
}
