using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

const string appRoot = @"C:\inetpub\wwwroot\AlfaCore";
if (args.Length == 2 && args[0] == "--check-load")
{
    try
    {
        var root = Path.GetFullPath(args[1]);
        ConfigureResolver(root);
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(root, "AlfaCore.dll"));
        foreach (var name in new[] { "AlfaCore.Services.WhatsAppRuntimeCredentialResolver", "AlfaCore.Services.WhatsAppSecureVault", "AlfaCore.Services.WhatsAppAssetOwnershipStore" })
            if (assembly.GetType(name, throwOnError: true)?.GetConstructors().Length == 0) throw new TypeLoadException(name);
        Console.WriteLine("ASSEMBLY_LOAD=OK (sin consultar SQL, certificados ni Meta)");
        return 0;
    }
    catch (Exception ex) { Console.WriteLine($"ASSEMBLY_LOAD=ERROR ({ex.GetType().Name})"); return 1; }
}
if (!OperatingSystem.IsWindows() || !File.Exists(Path.Combine(appRoot, "AlfaCore.dll")))
{
    Console.WriteLine("ERROR: ejecutar en el servidor Windows donde está instalado AlfaCore.");
    return 1;
}

try
{
    ConfigureResolver(appRoot);
    Environment.CurrentDirectory = appRoot;
    var identityOnly = args.Length == 1 && args[0] == "--identity";
    var recipient = args.Length == 2 && args[0] == "--send-test" ? args[1] : null;
    if (args.Length > 0 && !identityOnly && (recipient is null || !System.Text.RegularExpressions.Regex.IsMatch(recipient, @"^\+[1-9][0-9]{7,14}$")))
        throw new ArgumentException("Opción desconocida.");
    return await Diagnostic.RunAsync(appRoot, identityOnly, recipient);
}
catch (Exception ex)
{
    Console.WriteLine($"ERROR: {ex.GetType().Name}. No se muestran detalles que puedan contener secretos.");
    return 1;
}

static void ConfigureResolver(string root)
{
    var resolver = new AssemblyDependencyResolver(Path.Combine(root, "AlfaCore.dll"));
    AssemblyLoadContext.Default.Resolving += (context, name) =>
    {
        var path = resolver.ResolveAssemblyToPath(name);
        if (path is null && File.Exists(Path.Combine(root, name.Name + ".dll")))
            path = Path.Combine(root, name.Name + ".dll");
        return path is null ? null : context.LoadFromAssemblyPath(path);
    };
    AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
    {
        var path = resolver.ResolveUnmanagedDllToPath(name);
        return path is null ? IntPtr.Zero : NativeLibrary.Load(path);
    };
}
