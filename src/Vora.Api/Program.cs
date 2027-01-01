using Vora.Api.Extensions;
using Vora.Application.Comics.Pdf;

if (PdfPageHost.IsRequested(args)) return PdfPageHost.Run(args);

var builder = WebApplication.CreateBuilder(VoraHostOptions.For(args));

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 100L * 1024 * 1024);

builder.AddVoraServices();

var app = builder.Build();

app.UseVoraPipeline();
app.MapVoraEndpoints();

await app.RunVoraStartupTasksAsync();

app.Run();
return 0;

public partial class Program { }
