using ConstructionSite;
using ConstructionSite.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectExpenseCurrencyKeyTests
{
    [Fact]
    public async Task Changing_currency_on_a_tracked_expense_throws_because_payment_ownership_uses_currency_key()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new ApplicationDbContext(options);
        var expense = new ProjectExpense
        {
            Id = Guid.NewGuid(), CompanyId = Guid.NewGuid(), ProjectId = Guid.NewGuid(),
            Description = "Generator fuel", Category = ProjectExpenseCategory.Fuel,
            Amount = 80m, CurrencyCode = "ETB", ExpenseDate = new DateOnly(2026, 12, 1)
        };
        db.ProjectExpenses.Add(expense);
        await db.SaveChangesAsync();

        expense.CurrencyCode = "USD";
        var error = Assert.Throws<InvalidOperationException>(() => db.ChangeTracker.DetectChanges());
        Assert.Contains("CurrencyCode' is part of a key and so cannot be modified", error.Message);
    }
}
