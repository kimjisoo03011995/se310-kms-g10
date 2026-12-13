using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<KmsDbContext>(options => options.UseMySQL(
    builder.Configuration.GetConnectionString("Kms") ?? "Server=localhost;Database=kms;User ID=kms"));

var app = builder.Build();
app.MapGet("/", () => Results.Text(
    "SE310 · KMS · Nhóm G10 · Ứng dụng khởi tạo",
    "text/plain; charset=utf-8"));
app.MapHealthChecks("/health");

app.Run();
