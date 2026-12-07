using FarmaciaEliseu.PrintAgent;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy
        .AllowAnyOrigin()
        .AllowAnyHeader()
        .AllowAnyMethod());
});

var app = builder.Build();
app.UseCors();

app.MapGet("/status", () =>
{
    var impressora = RawPrinterHelper.ObterImpressoraPadrao();
    return Results.Ok(new { ok = true, impressoraPadrao = impressora });
});

app.MapPost("/imprimir", (ImprimirRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Base64))
    {
        return Results.BadRequest(new { ok = false, erro = "Campo 'base64' é obrigatório." });
    }

    var impressora = string.IsNullOrWhiteSpace(req.Impressora)
        ? RawPrinterHelper.ObterImpressoraPadrao()
        : req.Impressora;

    if (string.IsNullOrWhiteSpace(impressora))
    {
        return Results.Problem("Nenhuma impressora padrão configurada neste computador.");
    }

    try
    {
        var bytes = Convert.FromBase64String(req.Base64);
        RawPrinterHelper.SendBytesToPrinter(impressora, bytes);
        return Results.Ok(new { ok = true, impressora });
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

app.Run("http://localhost:9123");

record ImprimirRequest(string Base64, string? Impressora);
