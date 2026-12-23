using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectWorkerInputValidatorTests
{
    [Fact]
    public void Valid_worker_input_is_trimmed_and_email_is_normalized()
    {
        var valid = ProjectWorkerInputValidator.TryNormalize(
            new CreateProjectWorkerRequest("  Hana Bekele  ", " +251 911 222333 ",
                "  HANA@example.test ", "  Electrician  ", "  Site lead  "),
            out var normalized, out var errors);

        Assert.True(valid);
        Assert.Empty(errors);
        Assert.Equal("Hana Bekele", normalized!.FullName);
        Assert.Equal("+251 911 222333", normalized.PhoneNumber);
        Assert.Equal("hana@example.test", normalized.EmailAddress);
        Assert.Equal("Electrician", normalized.JobTitle);
        Assert.Equal("Site lead", normalized.Notes);
    }

    [Fact]
    public void Invalid_worker_fields_are_rejected_without_partial_normalization()
    {
        var valid = ProjectWorkerInputValidator.TryNormalize(
            new CreateProjectWorkerRequest(" ", "bad#phone", "not-an-email", new string('t', 101), new string('n', 1001)),
            out var normalized, out var errors);

        Assert.False(valid);
        Assert.Null(normalized);
        Assert.Contains(nameof(CreateProjectWorkerRequest.FullName), errors.Keys);
        Assert.Contains(nameof(CreateProjectWorkerRequest.PhoneNumber), errors.Keys);
        Assert.Contains(nameof(CreateProjectWorkerRequest.EmailAddress), errors.Keys);
        Assert.Contains(nameof(CreateProjectWorkerRequest.JobTitle), errors.Keys);
        Assert.Contains(nameof(CreateProjectWorkerRequest.Notes), errors.Keys);
    }
}
