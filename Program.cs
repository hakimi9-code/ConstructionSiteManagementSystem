using System.Text.Json.Serialization;
using ConstructionSite;
using ConstructionSite.Auth;
using ConstructionSite.Data;
using ConstructionSite.Endpoints;
using ConstructionSite.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

var isProduction = builder.Environment.IsProduction();
var usesLocalHttpAntiforgery = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");
builder.Services.AddIdentity<AppUser, IdentityRole<Guid>>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders()
    .AddSignInManager<ActiveAccountSignInManager>();
builder.Services.Configure<IdentityOptions>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedEmail = true;
    options.SignIn.RequireConfirmedAccount = true;
    options.Password.RequiredLength = 12;
    options.Password.RequiredUniqueChars = 4;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
});
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(24));

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "cmp.session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = isProduction ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.Path = "/";
    options.Cookie.IsEssential = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    options.EventsType = typeof(AccountStatusCookieEvents);
    options.LoginPath = "/api/v1/auth/login";
    options.AccessDeniedPath = "/api/v1/auth/login";
    options.ReturnUrlParameter = "returnUrl";
});

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "cmp.csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = usesLocalHttpAntiforgery ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.Path = "/";
});

builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<ICompanyCreationService, CompanyCreationService>();
builder.Services.AddScoped<ICompanyAccessService, CompanyAccessService>();
builder.Services.AddScoped<ICompanyPermissionEvaluator, CompanyPermissionEvaluator>();
builder.Services.AddScoped<ICompanyProfileService, CompanyProfileService>();
builder.Services.AddScoped<ICompanyOwnershipTransferService, CompanyOwnershipTransferService>();
builder.Services.AddScoped<ICompanyMembershipManagementService, CompanyMembershipManagementService>();
builder.Services.AddScoped<IProjectPermissionEvaluator, ProjectPermissionEvaluator>();
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<IProjectTaskService, ProjectTaskService>();
builder.Services.AddScoped<IProjectWorkerService, ProjectWorkerService>();
builder.Services.AddScoped<IProjectMaterialService, ProjectMaterialService>();
builder.Services.AddScoped<IProjectEquipmentService, ProjectEquipmentService>();
builder.Services.AddScoped<IProjectExpenseService, ProjectExpenseService>();
builder.Services.AddScoped<IProjectExpensePaymentService, ProjectExpensePaymentService>();
builder.Services.AddScoped<IProjectFinancialReportService, ProjectFinancialReportService>();
builder.Services.AddScoped<ICompanyInvitationService, CompanyInvitationService>();
builder.Services.AddScoped<ICompanyInvitationAcceptanceService, CompanyInvitationAcceptanceService>();
builder.Services.AddSingleton<ICompanyIdSlugCandidateGenerator, SecureCompanyIdSlugCandidateGenerator>();
builder.Services.AddScoped<AccountStatusCookieEvents>();
builder.Services.AddScoped<IIdentityEmailSender, SmtpIdentityEmailSender>();
builder.Services.Configure<SmtpEmailOptions>(builder.Configuration.GetSection("Email:Smtp"));
builder.Services.Configure<ConfirmationLinkOptions>(builder.Configuration.GetSection("Email:ConfirmationLink"));

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapCompanyEndpoints();
app.MapProjectEndpoints();
app.MapProjectTaskEndpoints();
app.MapProjectWorkerEndpoints();
app.MapProjectMaterialEndpoints();
app.MapProjectEquipmentEndpoints();
app.MapProjectExpenseEndpoints();
app.MapProjectExpensePaymentEndpoints();
app.MapProjectFinancialReportEndpoints();
app.MapInvitationEndpoints();
// Legacy JSON-backed operational routes have been intentionally unmapped. They
// are global, unscoped, and not safe for a multi-tenant authenticated product.

app.Run();

public partial class Program { }
