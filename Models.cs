
namespace ConstructionSite;

public enum EquipmentStatus { Available, InUse, UnderMaintenance }
public enum TaskStatus { Pending, InProgress, Completed }
public enum Priority { Low, Medium, High }

public interface IEntity
{
    string Id { get; }
}

public class Worker : IEntity
{
    public string Id { get; set; } = "";
    public Guid SiteId { get; set; }
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";

    public Site Site { get; set; } = null!;
    public ICollection<WorkTask> Tasks { get; set; } = new List<WorkTask>();
}

public class Material : IEntity
{
    public string Id { get; set; } = "";
    public Guid SiteId { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public int MinimumLevel { get; set; }
    public string Unit { get; set; } = "units";
    public int TotalConsumed { get; set; }
    public int TotalReceived { get; set; }

    public Site Site { get; set; } = null!;
}

public class Equipment : IEntity
{
    public string Id { get; set; } = "";
    public Guid SiteId { get; set; }
    public string Name { get; set; } = "";
    public DateTime NextMaintenance { get; set; }
    public EquipmentStatus Status { get; set; }
    public List<DateTime> History { get; set; } = new();

    public Site Site { get; set; } = null!;
}

public class WorkTask : IEntity
{
    public string Id { get; set; } = "";
    public Guid SiteId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string WorkerId { get; set; } = "";
    public string WorkerName { get; set; } = "";
    public Priority Priority { get; set; }
    public DateTime? Deadline { get; set; }
    public TaskStatus Status { get; set; }

    public Site Site { get; set; } = null!;
    public Worker Worker { get; set; } = null!;
}

public class Notification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Guid SiteId { get; set; }
    public DateTime Time { get; set; }
    public string Message { get; set; } = "";

    public Site Site { get; set; } = null!;
}

public class SiteData
{
    public List<Worker> Workers { get; set; } = new();
    public List<Material> Materials { get; set; } = new();
    public List<Equipment> Equipment { get; set; } = new();
    public List<WorkTask> Tasks { get; set; } = new();
    public List<Notification> Notifications { get; set; } = new();
}
