var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();

var app = builder.Build();
app.MapGet("/", () => Results.Text(
    "SE310 · KMS · Nhóm G10 · Ứng dụng khởi tạo",
    "text/plain; charset=utf-8"));
app.MapHealthChecks("/health");

app.Run();
