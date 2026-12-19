using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ExpenseTracker.Models;
using ExpenseTracker.Services;
using ExpenseTracker.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ExpenseTracker.Tests
{
    public class TransactionImportServiceTests
    {
        private static ApplicationDbContext GetDatabaseContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options;
            var context = new ApplicationDbContext(options);
            context.Database.EnsureCreated();
            return context;
        }

        private static MemoryStream ToStream(string csv) =>
            new MemoryStream(Encoding.UTF8.GetBytes(csv));

        [Fact]
        public async Task ParseAndPreviewAsync_ShouldParseCreditCardCsvFormatCorrectly()
        {
            var db = GetDatabaseContext();
            var userId = Guid.NewGuid();
            var service = new TransactionImportService(db);

            var csv = """
                Date,Time,Cardholder,Amount,Points,Balance,Status,Type,Merchant,Description
                2026-11-30,"1:30 AM","Azeem Virji",19.99,60,1744.53,Posted,Purchase,Apple,"APPLE.COM/BILL 866-712-7753 CA"
                2026-11-20,"3:00 PM","Azeem Virji",-293.56,-881,312.26,Posted,Refund,"Refund: Expedia","EXPEDIA 73546983463060 Seattle WA"
                2026-11-15,"9:00 AM","Azeem Virji",-500.00,0,0.00,Posted,Payment,"Autopay","ONLINE PAYMENT THANK YOU"
                2026-11-29,"2:00 PM","Azeem Virji",12.50,0,1757.03,Pending,Purchase,Starbucks,"STARBUCKS #1234"
                """;

            var result = await service.ParseAndPreviewAsync(ToStream(csv), "november.csv", userId, isAdmin: false);

            result.Rows.Should().HaveCount(4);
            result.ParseWarnings.Should().BeEmpty();

            var purchase = result.Rows[0];
            purchase.Date.Should().Be(new DateTime(2026, 11, 30));
            purchase.Name.Should().Be("Apple");
            purchase.Amount.Should().BeApproximately(19.99f, 0.001f);
            purchase.Note.Should().Be("APPLE.COM/BILL 866-712-7753 CA");
            purchase.Selected.Should().BeTrue();

            var refund = result.Rows[1];
            refund.Amount.Should().BeApproximately(-293.56f, 0.001f);
            refund.Selected.Should().BeTrue();

            var payment = result.Rows[2];
            payment.IsPayment.Should().BeTrue();
            payment.Selected.Should().BeFalse();

            var pending = result.Rows[3];
            pending.IsPending.Should().BeTrue();
            pending.Selected.Should().BeFalse();
        }

        [Fact]
        public async Task ParseAndPreviewAsync_ShouldDetectExactAndPossibleDuplicates()
        {
            var db = GetDatabaseContext();
            var userId = Guid.NewGuid();
            var subscriptions = new Category { CategoryId = 1, Title = "Subscriptions", Type = TransactionType.Expense, UserId = userId };
            var food = new Category { CategoryId = 2, Title = "Food", Type = TransactionType.Expense, UserId = userId };
            db.Categories.AddRange(subscriptions, food);

            // Manually entered "Gemini" for $19.99 on Nov 30, and exact "Chipotle" on Nov 25
            db.Transactions.AddRange(
                new Transaction { TransactionId = 1, Name = "Gemini", Amount = 19.99f, CategoryId = 1, Date = new DateTime(2026, 11, 30), UserId = userId },
                new Transaction { TransactionId = 2, Name = "Chipotle", Amount = 14.25f, CategoryId = 2, Date = new DateTime(2026, 11, 25), UserId = userId }
            );
            await db.SaveChangesAsync();

            var service = new TransactionImportService(db);
            var csv = """
                Date,Time,Cardholder,Amount,Points,Balance,Status,Type,Merchant,Description
                2026-11-30,"1:30 AM","Azeem Virji",19.99,60,1744.53,Posted,Purchase,Apple,"APPLE.COM/BILL"
                2026-11-25,"12:15 PM","Azeem Virji",14.25,40,1724.54,Posted,Purchase,Chipotle,"CHIPOTLE 0421"
                2026-11-22,"8:00 AM","Azeem Virji",5.50,10,1710.29,Posted,Purchase,Coffee,"LOCAL COFFEE"
                """;

            var result = await service.ParseAndPreviewAsync(ToStream(csv), "nov.csv", userId, isAdmin: false);

            // Different name ("Apple" vs "Gemini") but same amount & date => PossibleDuplicate, auto-unchecked
            result.Rows[0].DuplicateStatus.Should().Be(DuplicateStatus.PossibleDuplicate);
            result.Rows[0].DuplicateReason.Should().Contain("Gemini");
            result.Rows[0].Selected.Should().BeFalse();

            // Same date, amount, and name => ExactDuplicate, auto-unchecked
            result.Rows[1].DuplicateStatus.Should().Be(DuplicateStatus.ExactDuplicate);
            result.Rows[1].Selected.Should().BeFalse();

            // Brand new transaction => None, checked
            result.Rows[2].DuplicateStatus.Should().Be(DuplicateStatus.None);
            result.Rows[2].Selected.Should().BeTrue();
        }

        [Fact]
        public async Task ParseAndPreviewAsync_ShouldFlagAmountMismatchForSameDateAndMerchant()
        {
            var db = GetDatabaseContext();
            var userId = Guid.NewGuid();
            var food = new Category { CategoryId = 1, Title = "Eating Out", Type = TransactionType.Expense, UserId = userId };
            db.Categories.Add(food);

            // Manually entered $18.03 (2-cent typo)
            db.Transactions.Add(new Transaction
            {
                TransactionId = 1,
                Name = "Gelo Cafe",
                Amount = 18.03f,
                CategoryId = 1,
                Date = new DateTime(2026, 11, 20),
                UserId = userId
            });
            await db.SaveChangesAsync();

            var service = new TransactionImportService(db);
            var csv = """
                Date,Time,Cardholder,Amount,Points,Balance,Status,Type,Merchant,Description
                2026-11-20,"1:00 PM","Azeem Virji",18.01,36,100.00,Posted,Purchase,"Gelo Cafe","GELO CAFE HENRICO VA"
                """;

            var result = await service.ParseAndPreviewAsync(ToStream(csv), "nov.csv", userId, isAdmin: false);

            result.Rows[0].DuplicateStatus.Should().Be(DuplicateStatus.AmountMismatch);
            result.Rows[0].DuplicateReason.Should().Contain("Gelo Cafe");
            result.Rows[0].DuplicateReason.Should().Contain("$18.03");
            result.Rows[0].Selected.Should().BeFalse();
        }

        [Fact]
        public async Task ParseAndPreviewAsync_ShouldAutoSuggestCategoriesFromHistoryIncludingRefundPrefix()
        {
            var db = GetDatabaseContext();
            var userId = Guid.NewGuid();
            var travel = new Category { CategoryId = 10, Title = "Travel", Type = TransactionType.Expense, UserId = userId };
            var tech = new Category { CategoryId = 11, Title = "Subscriptions", Type = TransactionType.Expense, UserId = userId };
            db.Categories.AddRange(travel, tech);

            db.Transactions.AddRange(
                new Transaction { TransactionId = 1, Name = "Expedia", Amount = 293.56f, CategoryId = 10, Date = new DateTime(2026, 10, 10), UserId = userId },
                new Transaction { TransactionId = 2, Name = "Apple", Amount = 19.99f, CategoryId = 11, Date = new DateTime(2026, 10, 30), UserId = userId }
            );
            await db.SaveChangesAsync();

            var service = new TransactionImportService(db);
            var csv = """
                Date,Time,Cardholder,Amount,Points,Balance,Status,Type,Merchant,Description
                2026-11-30,"1:30 AM","Azeem Virji",19.99,60,1744.53,Posted,Purchase,Apple,"APPLE.COM/BILL"
                2026-11-20,"3:00 PM","Azeem Virji",-293.56,-881,312.26,Posted,Refund,"Refund: Expedia","EXPEDIA 735469"
                """;

            var result = await service.ParseAndPreviewAsync(ToStream(csv), "nov.csv", userId, isAdmin: false);

            result.Rows[0].CategoryId.Should().Be(11);
            result.Rows[1].CategoryId.Should().Be(10);
        }

        [Fact]
        public async Task ParseAndPreviewAsync_ShouldAutoSuggestCategoryFromPastNoteWhenMerchantWasRenamed()
        {
            var db = GetDatabaseContext();
            var userId = Guid.NewGuid();
            var subscriptions = new Category { CategoryId = 20, Title = "Subscriptions", Type = TransactionType.Expense, UserId = userId };
            db.Categories.Add(subscriptions);

            // User previously renamed "Apple" -> "Gemini", while Note preserved the bank description
            db.Transactions.Add(new Transaction
            {
                TransactionId = 1,
                Name = "Gemini",
                Note = "APPLE.COM/BILL 866-712-7753 CA",
                Amount = 19.99f,
                CategoryId = 20,
                Date = new DateTime(2026, 10, 30),
                UserId = userId
            });
            await db.SaveChangesAsync();

            var service = new TransactionImportService(db);
            var csv = """
                Date,Time,Cardholder,Amount,Points,Balance,Status,Type,Merchant,Description
                2026-11-30,"1:30 AM","Azeem Virji",19.99,60,1744.53,Posted,Purchase,Apple,"APPLE.COM/BILL 866-712-7753 CA"
                """;

            var result = await service.ParseAndPreviewAsync(ToStream(csv), "nov.csv", userId, isAdmin: false);

            result.Rows[0].CategoryId.Should().Be(20);
            result.Rows[0].SuggestedCategoryReason.Should().Contain("Gemini");
        }

        [Fact]
        public async Task ImportTransactionsAsync_ShouldOnlySaveSelectedRowsWithAccessibleCategories()
        {
            var db = GetDatabaseContext();
            var userA = Guid.NewGuid();
            var userB = Guid.NewGuid();

            db.Categories.AddRange(
                new Category { CategoryId = 1, Title = "Tech", Type = TransactionType.Expense, UserId = userA },
                new Category { CategoryId = 2, Title = "Other User Cat", Type = TransactionType.Expense, UserId = userB }
            );
            await db.SaveChangesAsync();

            var service = new TransactionImportService(db);
            var rows = new[]
            {
                new ImportTransactionRowViewModel { Selected = true, Date = new DateTime(2026, 11, 30), Name = "Apple", Amount = 19.99f, CategoryId = 1, Note = new string('x', 100) },
                new ImportTransactionRowViewModel { Selected = false, Date = new DateTime(2026, 11, 29), Name = "Skipped", Amount = 10f, CategoryId = 1 },
                new ImportTransactionRowViewModel { Selected = true, Date = new DateTime(2026, 11, 28), Name = "Unauthorized Cat", Amount = 50f, CategoryId = 2 }
            };

            var importedCount = await service.ImportTransactionsAsync(rows, userA, isAdmin: false);

            importedCount.Should().Be(1);
            var saved = await db.Transactions.ToListAsync();
            saved.Should().HaveCount(1);
            saved[0].Name.Should().Be("Apple");
            saved[0].UserId.Should().Be(userA);
            saved[0].Note!.Length.Should().Be(75);
        }
    }
}
