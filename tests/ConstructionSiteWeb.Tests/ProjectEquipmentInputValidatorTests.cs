using ConstructionSite;
using ConstructionSite.Contracts.Projects;
using ConstructionSite.Services;
using Xunit;

namespace ConstructionSiteWeb.Tests;

public sealed class ProjectEquipmentInputValidatorTests
{
    [Fact]
    public void Accepts_normal_equipment_details()
    {
        Assert.True(ProjectEquipmentInputValidator.IsValid(new CreateProjectEquipmentRequest("Excavator", "Earthmoving", null, "EX-01", "Maker", "M1", null, 125000m, ProjectEquipmentCondition.Good, null)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.234)]
    public void Rejects_invalid_purchase_cost(decimal cost)
    {
        Assert.False(ProjectEquipmentInputValidator.IsValid(new CreateProjectEquipmentRequest("Excavator", "Earthmoving", null, null, null, null, null, cost, ProjectEquipmentCondition.Good, null)));
    }

    [Fact]
    public void Rejects_invalid_enum_and_control_characters()
    {
        Assert.False(ProjectEquipmentInputValidator.IsValid(new CreateProjectEquipmentRequest("Bad\nName", "Earthmoving", null, null, null, null, null, null, ProjectEquipmentCondition.Good, null)));
        Assert.False(ProjectEquipmentInputValidator.IsValid(new CreateProjectEquipmentRequest("Excavator", "Earthmoving", null, null, null, null, null, null, (ProjectEquipmentCondition)99, null)));
    }

    [Fact]
    public void Validates_maintenance_cost_and_required_fields()
    {
        Assert.True(ProjectEquipmentInputValidator.IsValid(new ProjectEquipmentMaintenanceRequest("Service", "Oil and filter", new DateOnly(2026, 12, 1), 25m, null, null)));
        Assert.False(ProjectEquipmentInputValidator.IsValid(new ProjectEquipmentMaintenanceRequest("", "Oil and filter", new DateOnly(2026, 12, 1), null, null, null)));
    }
}
