using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectExpensePaymentInputValidatorTests
{
    [Fact]
    public void Positive_two_decimal_payment_with_valid_method_is_accepted()
    {
        Assert.True(ProjectExpensePaymentInputValidator.TryValidate(new RecordProjectExpensePaymentRequest(12.50m, new DateOnly(2026, 12, 1), ProjectExpensePaymentMethod.Cash, null, null), out var errors));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    public void Invalid_amounts_are_rejected(decimal amount)
    {
        Assert.False(ProjectExpensePaymentInputValidator.TryValidate(new RecordProjectExpensePaymentRequest(amount, new DateOnly(2026, 12, 1), ProjectExpensePaymentMethod.Cash, null, null), out var errors));
        Assert.Contains(nameof(RecordProjectExpensePaymentRequest.Amount), errors.Keys);
    }

    [Fact]
    public void Invalid_method_and_missing_reversal_reason_are_rejected()
    {
        Assert.False(ProjectExpensePaymentInputValidator.TryValidate(new RecordProjectExpensePaymentRequest(1m, new DateOnly(2026, 12, 1), (ProjectExpensePaymentMethod)90, null, null), out var errors));
        Assert.False(ProjectExpensePaymentInputValidator.TryValidate(new ReverseProjectExpensePaymentRequest("  "), out _, out var reversalErrors));
        Assert.Contains(nameof(ReverseProjectExpensePaymentRequest.Reason), reversalErrors.Keys);
    }
}
