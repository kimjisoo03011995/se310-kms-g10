using Kms.Web.Attendance;
using Kms.Web.Camera;
using Kms.Web.Data;
using Kms.Web.School;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<KmsDbContext>(options => options.UseMySQL(
    builder.Configuration.GetConnectionString("Kms") ?? "Server=localhost;Database=kms;User ID=kms"));
builder.Services.AddIdentityCore<KmsUser>().AddRoles<IdentityRole<long>>()
    .AddEntityFrameworkStores<KmsDbContext>().AddSignInManager();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddAuthorization();
builder.Services.AddRazorPages();
builder.Services.AddAntiforgery(options => options.HeaderName = AttendanceEndpoints.AntiforgeryHeader);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AttendanceScope>();
builder.Services.AddScoped<ArrivalAndMeals>();
builder.Services.AddScoped<Pickup>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<JournalService>();
builder.Services.AddScoped<CameraScope>();
builder.Services.AddSingleton<INvrAdapter, SimulatedNvrAdapter>();
builder.Services.AddScoped<CameraService>();
builder.Services.AddHostedService<CameraExportWorker>();

var app = builder.Build();
if (app.Configuration.GetValue<bool>("Setup:InitializeManagement"))
{
    await SchoolSetup.Initialize(app.Services, app.Configuration);
    return;
}
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.MapAttendance();
app.MapCamera();
app.MapHealthChecks("/health");

app.Run();
