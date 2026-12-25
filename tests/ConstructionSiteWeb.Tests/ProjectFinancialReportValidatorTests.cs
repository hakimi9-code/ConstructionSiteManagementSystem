using ConstructionSite.Services;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectFinancialReportValidatorTests
{
    [Fact]
    public void Date_ranges_are_optional_and_inclusive_ordered()
    {
        Assert.True(ProjectFinancialReportValidator.IsValidDateRange(null, null));
        Assert.True(ProjectFinancialReportValidator.IsValidDateRange(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1)));
        Assert.False(ProjectFinancialReportValidator.IsValidDateRange(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)));
    }

    [Theory]
    [InlineData(1, 25, true)]
    [InlineData(0, 25, false)]
    [InlineData(1, 101, false)]
    public void Payment_activity_pagination_is_bounded(int page, int pageSize, bool expected) =>
        Assert.Equal(expected, ProjectFinancialReportValidator.IsValidPaymentPage(page, pageSize));
}
