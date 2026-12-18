using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Models;

namespace ExpenseTracker.ViewModels
{
    public class CategoryViewModel
    {
        public int CategoryId { get; set; }

        [Required(ErrorMessage = "Title is required")]
        [MaxLength(50, ErrorMessage = "Title cannot exceed 50 characters")]
        public string Title { get; set; } = string.Empty;

        [MaxLength(5, ErrorMessage = "Icon cannot exceed 5 characters")]
        public string? Icon { get; set; }

        public TransactionType Type { get; set; } = TransactionType.Expense;

        [Range(0, 100, ErrorMessage = "Default budget percentage must be between 0 and 100")]
        public float? DefaultTargetPercentage { get; set; }
    }
}
