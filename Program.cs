using System.Text.Json.Serialization;
using ConstructionSite;
using TaskStatus = ConstructionSite.TaskStatus;
using Microsoft.EntityFrameworkCore;
using ConstructionSite.Data;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://localhost:5000");

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter());
});

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection")
    )
);

var app = builder.Build();

var site = new SiteService();
var gate = new object();


// Subscriber: every event is stored as a persistent notification
void OnEvent(object sender, SiteEventArgs e)
{
    site.Data.Notifications.Insert(0, new Notification { Time = DateTime.Now, Message = e.Message });
    if (site.Data.Notifications.Count > 200) site.Data.Notifications.RemoveAt(200);
    site.Save();
}
site.LowStock += OnEvent;
site.MaterialConsumed += OnEvent;
site.MaterialReceived += OnEvent;
site.MaintenanceDue += OnEvent;
site.EquipmentServiced += OnEvent;
site.WorkerAssigned += OnEvent;
site.TaskStarted += OnEvent;
site.TaskCompleted += OnEvent;
site.DeadlineApproaching += OnEvent;

// Timer event: runs the maintenance and deadline checks every 30 seconds
var timer = new System.Timers.Timer(30000);
timer.Elapsed += (s, e) =>
{
    try { lock (gate) site.RunChecks(); }
    catch (Exception ex) { app.Logger.LogError(ex, "Periodic check failed"); }
};
timer.AutoReset = true;
timer.Start();
app.Lifetime.ApplicationStopping.Register(() =>
{
    timer.Stop();
    timer.Dispose();
});
lock (gate) site.RunChecks();

IResult Run(Action action)
{
    try { lock (gate) action(); return Results.Ok(); }
    catch (ValidationException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (NotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unexpected error");
        return Results.Json(new { error = "Unexpected server error." }, statusCode: 500);
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/state", () =>
{
    lock (gate)
        return Results.Ok(new
        {
            workers = site.Data.Workers,
            materials = site.Data.Materials,
            equipment = site.Data.Equipment,
            tasks = site.Data.Tasks,
            progress = site.Progress,
            notifications = site.Data.Notifications.Take(200)
        });
});

app.MapPost("/api/workers", (WorkerIn x) => Run(() => site.AddWorker(x.Name, x.Role)));
app.MapDelete("/api/workers/{id}", (string id) => Run(() => site.RemoveWorker(id)));

app.MapPost("/api/materials", (MaterialIn x) => Run(() => site.AddMaterial(x.Name, x.Unit, x.Quantity, x.Minimum)));
app.MapPost("/api/materials/{id}/consume", (string id, AmountIn x) => Run(() => site.ConsumeMaterial(id, x.Amount)));
app.MapPost("/api/materials/{id}/receive", (string id, AmountIn x) => Run(() => site.ReceiveMaterial(id, x.Amount)));
app.MapDelete("/api/materials/{id}", (string id) => Run(() => site.Remove(site.Data.Materials, id)));

app.MapPost("/api/equipment", (EquipmentIn x) => Run(() => site.AddEquipment(x.Name, x.Due)));
app.MapPost("/api/equipment/{id}/status", (string id, StatusIn x) => Run(() => site.SetEquipmentStatus(id, x.Status)));
app.MapPost("/api/equipment/{id}/service", (string id) => Run(() => site.ServiceEquipment(id)));
app.MapDelete("/api/equipment/{id}", (string id) => Run(() => site.Remove(site.Data.Equipment, id)));

app.MapPost("/api/tasks", (TaskIn x) => Run(() => site.AddTask(x.Title, x.Description, x.WorkerId, x.Priority, x.Deadline)));
app.MapPost("/api/tasks/{id}/start", (string id) => Run(() => site.StartTask(id)));
app.MapPost("/api/tasks/{id}/complete", (string id) => Run(() => site.CompleteTask(id)));
app.MapDelete("/api/tasks/{id}", (string id) => Run(() => site.Remove(site.Data.Tasks, id)));

app.MapPut("/api/workers/{id}", (string id, WorkerIn x) => Run(() => site.EditWorker(id, x.Name, x.Role)));
app.MapPut("/api/materials/{id}", (string id, MaterialEditIn x) => Run(() => site.EditMaterial(id, x.Name, x.Unit, x.Minimum)));
app.MapPut("/api/equipment/{id}", (string id, EquipmentIn x) => Run(() => site.EditEquipment(id, x.Name, x.Due)));
app.MapPut("/api/tasks/{id}", (string id, TaskIn x) => Run(() =>
    site.EditTask(id, x.Title, x.Description, x.WorkerId, x.Priority, x.Deadline)));

app.Run();

record WorkerIn(string? Name, string? Role);
record MaterialIn(string? Name, string? Unit, int Quantity, int Minimum);
record MaterialEditIn(string? Name, string? Unit, int Minimum);
record AmountIn(int Amount);
record EquipmentIn(string? Name, DateTime Due);
record StatusIn(EquipmentStatus Status);
record TaskIn(string? Title, string? Description, string? WorkerId, Priority Priority, DateTime? Deadline);
