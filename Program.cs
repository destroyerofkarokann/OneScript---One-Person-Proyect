using OneScript;

// Uso: dotnet run -- [--assets <carpeta>] [--port <puerto>]
string assets = "../Assets";
int port = 5050;
for (int i = 0; i + 1 < args.Length; i++)
{
    if (args[i] == "--assets") assets = args[i + 1];
    if (args[i] == "--port" && int.TryParse(args[i + 1], out int p)) port = p;
}

try
{
    using var engine = new OneScriptEngine(Path.GetFullPath(assets), port);
    engine.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Error("Fallo fatal: " + ex);
    return 1;
}
