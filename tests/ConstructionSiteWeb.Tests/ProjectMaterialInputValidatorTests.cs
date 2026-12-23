using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using System.Globalization;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectMaterialInputValidatorTests
{
    [Fact]
    public void Valid_input_is_normalized_and_defaults_currency_to_etb()
    {
        var valid = ProjectMaterialInputValidator.TryNormalize(new CreateProjectMaterialRequest(
            "  Cement  ", "  OPC  ", "  Building Materials ", " BAG ", 2.500m, 125.25m,
            null, "  Supplier  ", null), out var input, out var errors);
        Assert.True(valid);
        Assert.Empty(errors);
        Assert.Equal("Cement", input!.Name);
        Assert.Equal("building materials", input.Category);
        Assert.Equal("bag", input.UnitCode);
        Assert.Equal("ETB", input.CurrencyCode);
        Assert.Equal("Supplier", input.SupplierName);
    }

    [Theory]
    [InlineData("", "Cement", "kg", 0, null)]
    [InlineData("Cement", "", "kg", 0, null)]
    [InlineData("Cement", "Bulk", "not-a-unit", 0, null)]
    [InlineData("Cement", "Bulk", "kg", -1, null)]
    [InlineData("Cement", "Bulk", "kg", 1.0001, null)]
    [InlineData("Cement", "Bulk", "kg", 0, "-0.01")]
    public void Invalid_material_fields_are_rejected(string name, string category, string unit, decimal minimum, string? cost)
    {
        Assert.False(ProjectMaterialInputValidator.TryNormalize(new CreateProjectMaterialRequest(name, null,
            category, unit, minimum, cost is null ? null : decimal.Parse(cost, CultureInfo.InvariantCulture), "ETB", null, null), out _, out var errors));
        Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData(1.250, true)]
    [InlineData(0, false)]
    [InlineData(-0.1, true)]
    [InlineData(1.0001, false)]
    public void Stock_changes_must_be_nonzero_and_fit_database_precision(decimal quantity, bool expected)
    {
        Assert.Equal(expected, ProjectMaterialInputValidator.IsValidStock(quantity));
    }
}
