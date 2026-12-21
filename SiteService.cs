using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConstructionSite;

public delegate void SiteEventHandler(object sender, SiteEventArgs e);

public class SiteEventArgs : EventArgs
{
    public string Message { get; }
    public SiteEventArgs(string message) => Message = message;
}

public class ValidationException(string message) : Exception(message);
public class NotFoundException(string message) : Exception(message);

// Publisher: business rules live here and events are raised from here
public class SiteService
{
    public event SiteEventHandler? LowStock, MaterialConsumed, MaterialReceived;
    public event SiteEventHandler? MaintenanceDue, EquipmentServiced;
    public event SiteEventHandler? WorkerAssigned, TaskStarted, TaskCompleted, DeadlineApproaching;
    public event EventHandler? DataChanged;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string path = Path.Combine(AppContext.BaseDirectory, "site.json");
    private readonly HashSet<string> warned = new();
    public SiteData Data { get; }

    public SiteService()
    {
        Data = Load();
        DataChanged += (s, e) => Save();
    }

    private SiteData Load()
    {
        if (!File.Exists(path)) return new();
        try { return JsonSerializer.Deserialize<SiteData>(File.ReadAllText(path), Json) ?? new(); }
        catch (JsonException)
        {
            File.Move(path, path + ".bad", true); // keep the damaged file, start fresh
            return new();
        }
    }

    // Write to a temporary file first so a crash cannot leave a half-written file
    public void Save()
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Data, Json));
        File.Move(temp, path, true);
    }

    public double Progress => Data.Tasks.Count == 0 ? 0
        : 100.0 * Data.Tasks.Count(t => t.Status == TaskStatus.Completed) / Data.Tasks.Count;

    private void Changed() => DataChanged?.Invoke(this, EventArgs.Empty);
    private static string Clean(string? s) => (s ?? "").Trim();
    private static string NewId() => Guid.NewGuid().ToString("N");

    private static void Need(bool ok, string message)
    {
        if (!ok) throw new ValidationException(message);
    }

    private static void Unique(string name, IEnumerable<string> existing) =>
        Need(!existing.Contains(name, StringComparer.OrdinalIgnoreCase), "That name already exists.");

    private static T Find<T>(List<T> list, string id) where T : IEntity =>
        list.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Record not found.");

    // ---------- Workers ----------
    public void AddWorker(string? name, string? role)
    {
        name = Clean(name); role = Clean(role);
        Need(name.Length > 0, "Worker name is required.");
        Need(role.Length > 0, "Worker role is required.");
        Unique(name, Data.Workers.Select(w => w.Name));
        Data.Workers.Add(new Worker { Id = NewId(), Name = name, Role = role });
        Changed();
    }

    public void RemoveWorker(string id)
    {
        var worker = Find(Data.Workers, id);
        Need(!Data.Tasks.Any(t => t.WorkerId == id && t.Status != TaskStatus.Completed), "This worker has open tasks.");
        Data.Workers.Remove(worker);
        Changed();
    }

    // ---------- Materials ----------
    public void AddMaterial(string? name, string? unit, int quantity, int minimum)
    {
        name = Clean(name);
        Need(name.Length > 0, "Material name is required.");
        Need(quantity >= 0 && minimum >= 0, "Quantity and minimum level cannot be negative.");
        Unique(name, Data.Materials.Select(m => m.Name));
        var material = new Material { Id = NewId(), Name = name, Quantity = quantity, MinimumLevel = minimum,
            Unit = Clean(unit).Length > 0 ? Clean(unit) : "units" };
        Data.Materials.Add(material);
        Changed();
        CheckStock(material);
    }

    public void ConsumeMaterial(string id, int amount)
    {
        var m = Find(Data.Materials, id);
        Need(amount > 0, "Amount must be above zero.");
        Need(amount <= m.Quantity, "Not enough stock.");
        Need(m.TotalConsumed <= int.MaxValue - amount, "Total consumed quantity is too large.");
        m.Quantity -= amount;
        m.TotalConsumed = checked(m.TotalConsumed + amount);
        Changed();
        MaterialConsumed?.Invoke(this, new($"Used {amount} of {m.Name} ({m.Quantity} left)"));
        CheckStock(m);
    }

    public void ReceiveMaterial(string id, int amount)
    {
        var m = Find(Data.Materials, id);
        Need(amount > 0, "Amount must be above zero.");
        Need(m.Quantity <= int.MaxValue - amount && m.TotalReceived <= int.MaxValue - amount,
            "The received quantity is too large.");
        m.Quantity = checked(m.Quantity + amount);
        m.TotalReceived = checked(m.TotalReceived + amount);
        Changed();
        MaterialReceived?.Invoke(this, new($"Received {amount} of {m.Name} ({m.Quantity} in stock)"));
    }

    private void CheckStock(Material m)
    {
        if (m.Quantity <= m.MinimumLevel)
            LowStock?.Invoke(this, new($"Low stock: {m.Name} ({m.Quantity} left)"));
    }

    // ---------- Equipment ----------
    public void AddEquipment(string? name, DateTime due)
    {
        name = Clean(name);
        Need(name.Length > 0, "Equipment name is required.");
        Need(due.Year >= 2000, "Enter a valid maintenance date.");
        Unique(name, Data.Equipment.Select(e => e.Name));
        Data.Equipment.Add(new Equipment { Id = NewId(), Name = name, NextMaintenance = due.Date });
        Changed();
        RunChecks();
    }

    public void SetEquipmentStatus(string id, EquipmentStatus status)
    {
        var e = Find(Data.Equipment, id);
        Need(Enum.IsDefined(status), "Select a valid equipment status.");
        Need(e.Status != EquipmentStatus.UnderMaintenance, "Equipment is under maintenance: mark it serviced first.");
        Need(status != EquipmentStatus.UnderMaintenance, "Maintenance status is set automatically.");
        e.Status = status;
        Changed();
    }

    public void ServiceEquipment(string id)
    {
        var e = Find(Data.Equipment, id);
        e.NextMaintenance = DateTime.Today.AddDays(90);
        e.History.Add(DateTime.Today);
        e.Status = EquipmentStatus.Available;
        warned.Remove("m" + id);
        Changed();
        EquipmentServiced?.Invoke(this, new($"Serviced: {e.Name}. Next maintenance {e.NextMaintenance:d}"));
    }

    // ---------- Tasks ----------
    public void AddTask(string? title, string? description, string? workerId, Priority priority, DateTime? deadline)
    {
        title = Clean(title);
        Need(title.Length > 0, "Task title is required.");
        var worker = Data.Workers.FirstOrDefault(w => w.Id == workerId);
        Need(worker != null, "Select a worker.");
        Need(Enum.IsDefined(priority), "Select a valid task priority.");
        Need(deadline == null || deadline.Value.Date >= DateTime.Today, "Deadline cannot be in the past.");
        Data.Tasks.Add(new WorkTask
        {
            Id = NewId(), Title = title, Description = Clean(description), WorkerId = worker!.Id,
            WorkerName = worker.Name, Priority = priority, Deadline = deadline?.Date
        });
        Changed();
        WorkerAssigned?.Invoke(this, new($"{worker.Name} assigned to {title}"));
        RunChecks();
    }

    public void StartTask(string id)
    {
        var t = Find(Data.Tasks, id);
        Need(t.Status == TaskStatus.Pending, "Only pending tasks can be started.");
        t.Status = TaskStatus.InProgress;
        Changed();
        TaskStarted?.Invoke(this, new($"Task started: {t.Title}"));
    }

    public void CompleteTask(string id)
    {
        var t = Find(Data.Tasks, id);
        Need(t.Status != TaskStatus.Completed, "Task is already completed.");
        t.Status = TaskStatus.Completed;
        Changed();
        TaskCompleted?.Invoke(this, new($"Task completed: {t.Title}. Progress {Progress:0}%"));
    }

    // ---------- Edit ----------
    public void EditWorker(string id, string? name, string? role)
    {
        var w = Find(Data.Workers, id);
        name = Clean(name); role = Clean(role);
        Need(name.Length > 0 && role.Length > 0, "Worker name and role are required.");
        Unique(name, Data.Workers.Where(x => x.Id != id).Select(x => x.Name));
        w.Name = name; w.Role = role;
        foreach (var t in Data.Tasks.Where(t => t.WorkerId == id)) t.WorkerName = name;
        Changed();
    }

    public void EditMaterial(string id, string? name, string? unit, int minimum)
    {
        var m = Find(Data.Materials, id);
        name = Clean(name);
        Need(name.Length > 0, "Material name is required.");
        Need(minimum >= 0, "Minimum level cannot be negative.");
        Unique(name, Data.Materials.Where(x => x.Id != id).Select(x => x.Name));
        var u = Clean(unit);
        m.Name = name; m.Unit = u.Length > 0 ? u : "units"; m.MinimumLevel = minimum;
        Changed();
        CheckStock(m);
    }

    public void EditEquipment(string id, string? name, DateTime due)
    {
        var e = Find(Data.Equipment, id);
        name = Clean(name);
        Need(name.Length > 0, "Equipment name is required.");
        Need(due.Year >= 2000, "Enter a valid maintenance date.");
        Unique(name, Data.Equipment.Where(x => x.Id != id).Select(x => x.Name));
        e.Name = name; e.NextMaintenance = due.Date;
        warned.Remove("m" + id);
        Changed();
        RunChecks();
    }

    public void EditTask(string id, string? title, string? description, string? workerId, Priority priority, DateTime? deadline)
    {
        var t = Find(Data.Tasks, id);
        Need(t.Status != TaskStatus.Completed, "Completed tasks cannot be edited.");
        title = Clean(title);
        Need(title.Length > 0, "Task title is required.");
        var worker = Data.Workers.FirstOrDefault(w => w.Id == workerId);
        Need(worker != null, "Select a worker.");
        Need(Enum.IsDefined(priority), "Select a valid task priority.");
        Need(deadline == null || deadline.Value.Date >= DateTime.Today || deadline.Value.Date == t.Deadline?.Date,
            "Deadline cannot be in the past.");
        var newWorker = worker!.Id != t.WorkerId;
        t.Title = title; t.Description = Clean(description); t.Priority = priority; t.Deadline = deadline?.Date;
        t.WorkerId = worker.Id; t.WorkerName = worker.Name;
        warned.Remove("d" + id);
        Changed();
        if (newWorker) WorkerAssigned?.Invoke(this, new($"{worker.Name} assigned to {title}"));
        RunChecks();
    }

    // ---------- Generic delete (materials, equipment, tasks) ----------
    public void Remove<T>(List<T> list, string id) where T : IEntity
    {
        list.Remove(Find(list, id));
        Changed();
    }

    // ---------- Periodic check, called by a timer ----------
    public void RunChecks()
    {
        var today = DateTime.Today;
        var changed = false;

        foreach (var e in Data.Equipment.Where(e => e.Status != EquipmentStatus.UnderMaintenance))
        {
            if (e.NextMaintenance.Date <= today)
            {
                e.Status = EquipmentStatus.UnderMaintenance;
                changed = true;
                MaintenanceDue?.Invoke(this, new($"Maintenance overdue: {e.Name} is now under maintenance"));
            }
            else if (e.NextMaintenance.Date <= today.AddDays(3) && warned.Add("m" + e.Id))
                MaintenanceDue?.Invoke(this, new($"Maintenance due in {(e.NextMaintenance.Date - today).Days} day(s): {e.Name}"));
        }

        foreach (var t in Data.Tasks.Where(t => t.Status != TaskStatus.Completed
                 && t.Deadline != null && t.Deadline.Value.Date <= today.AddDays(2)))
            if (warned.Add("d" + t.Id))
                DeadlineApproaching?.Invoke(this, new($"Deadline {t.Deadline:d} for task: {t.Title}"));

        if (changed) Changed();
    }
}
