using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectExpenseInputValidatorTests
{
    [Fact]
    public void Valid_expense_is_trimmed_and_defaults_currency_to_etb()
    {
        Assert.True(ProjectExpenseInputValidator.TryNormalize(new CreateProjectExpenseRequest("  Aggregate delivery ", ProjectExpenseCategory.Transportation, 125.50m, null, new DateOnly(2026, 12, 1), " Supplier ", null, " note "), out var input, out var errors));
        Assert.Empty(errors); Assert.Equal("Aggregate delivery", input!.Description); Assert.Equal("ETB", input.CurrencyCode); Assert.Equal("Supplier", input.SupplierName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.01)]
    [InlineData(1.001)]
    public void Rejects_nonpositive_or_overprecision_amounts(decimal amount)
    {
        Assert.False(ProjectExpenseInputValidator.TryNormalize(new CreateProjectExpenseRequest("Fuel", ProjectExpenseCategory.Fuel, amount, "ETB", new DateOnly(2026, 12, 1), null, null, null), out _, out var errors));
        Assert.Contains(nameof(CreateProjectExpenseRequest.Amount), errors.Keys);
    }

    [Fact]
    public void Rejects_invalid_category_currency_date_and_control_characters()
    {
        Assert.False(ProjectExpenseInputValidator.TryNormalize(new CreateProjectExpenseRequest("x\ny", (ProjectExpenseCategory)99, 4m, "ET", null, null, null, null), out _, out var errors));
        Assert.Equal(4, errors.Count);
    }
}
