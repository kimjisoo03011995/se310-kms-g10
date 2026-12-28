using Kms.Web.Assistant;
using Kms.Web.Attendance;
using Kms.Web.Camera;
using Kms.Web.Care;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<KmsDbContext>(options => options.UseMySQL(
    builder.Configuration.GetConnectionString("Kms") ?? "Server=localhost;Database=kms;User ID=kms"));
builder.Services.AddIdentityCore<KmsUser>(options =>
    {
        options.User.AllowedUserNameCharacters = SchoolAccountRules.UsernameCharacters;
        options.Password.RequiredLength = SchoolAccountRules.PasswordMinLength;
    })
    .AddRoles<IdentityRole<long>>()
    .AddUserValidator<SchoolAccountRules>()
    .AddPasswordValidator<SchoolAccountRules>()
    .AddErrorDescriber<SchoolIdentityErrors>()
    .AddEntityFrameworkStores<KmsDbContext>()
    .AddSignInManager();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddAuthorization();
builder.Services.AddRazorPages();
builder.Services.AddAntiforgery(options => options.HeaderName = AttendanceEndpoints.AntiforgeryHeader);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AttendanceScope>();
builder.Services.AddScoped<ArrivalAndMeals>();
builder.Services.AddScoped<Pickup>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<EnrollmentCatalog>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<SchoolNavigation>();
builder.Services.AddScoped<JournalService>();
builder.Services.AddScoped<JournalPushSubscriptions>();
builder.Services.AddSingleton<JournalPushSettings>();
builder.Services.AddHttpClient("journal-push", client => client.Timeout = TimeSpan.FromSeconds(6))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddHostedService<JournalPushWorker>();
builder.Services.AddScoped<CameraScope>();
builder.Services.AddSingleton<INvrAdapter, SimulatedNvrAdapter>();
builder.Services.AddScoped<CameraService>();
builder.Services.AddHostedService<CameraExportWorker>();
builder.Services.AddScoped<CareScope>();
builder.Services.AddScoped<WhoGrowthSeeder>();
builder.Services.AddScoped<HealthService>();
builder.Services.AddScoped<NutritionService>();
builder.Services.AddScoped<MenuPlanningService>();
var assistantOptions = AssistantOptions.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(assistantOptions);
builder.Services.AddSingleton<AssistantSessionStore>();
builder.Services.AddSingleton<KmsPolicyTools>();
builder.Services.AddSingleton(sp =>
{
    var opts = sp.GetRequiredService<AssistantOptions>();
    return new AssistantService(
        opts,
        sp.GetRequiredService<AssistantSessionStore>(),
        sp.GetRequiredService<KmsPolicyTools>(),
        AssistantOptions.CreateChatClient(opts),
        sp.GetRequiredService<ILogger<AssistantService>>());
});

var app = builder.Build();
if (app.Configuration.GetValue<bool>("Push:GenerateKeys"))
{
    var keys = WebPush.VapidHelper.GenerateVapidKeys();
    Console.WriteLine($"Push__PublicKey={keys.PublicKey}");
    Console.WriteLine($"Push__PrivateKey={keys.PrivateKey}");
    return;
}
if (app.Configuration.GetValue<bool>("Setup:InitializeManagement"))
{
    await SchoolSetup.Initialize(app.Services, app.Configuration);
    return;
}
if (app.Configuration.GetValue<bool>("Setup:SeedDemo"))
{
    await SchoolDemoSeed.Run(app.Services, app.Environment, app.Configuration);
    await DemoReportingData.RunAsync(app.Services, app.Environment);
    return;
}
if (app.Configuration.GetValue<bool>("Setup:SeedReportingData"))
{
    await DemoReportingData.RunAsync(app.Services, app.Environment);
    return;
}
if (app.Configuration.GetValue<bool>("Setup:SeedWho"))
{
    await using var whoScope = app.Services.CreateAsyncScope();
    var seeded = await whoScope.ServiceProvider.GetRequiredService<WhoGrowthSeeder>().SeedAsync();
    Console.WriteLine($"WHO growth references ready: inserted={seeded.InsertedCount}, updated={seeded.UpdatedCount}, existing={seeded.ExistingCount}, total={seeded.TotalCatalogCount}.");
    return;
}
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapGet("/Account/Register", () => Results.Redirect("/Account/Login")).AllowAnonymous();
app.MapAttendance();
app.MapCamera();
app.MapHealth();
app.MapNutrition();
app.MapAssistant();
app.MapHealthChecks("/health");

app.Run();
