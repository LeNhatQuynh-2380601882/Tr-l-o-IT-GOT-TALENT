// Cong cu CLI `init` - Tu nhan dien du an web va sinh lop noi theo ho so YAML
Console.WriteLine("==============================================");
Console.WriteLine("  Enterprise AI - Auto Integration Tool (init)");
Console.WriteLine("==============================================");

var targetDir = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
Console.WriteLine($"Target project: {targetDir}");

if (!Directory.Exists(targetDir))
{
    Console.Error.WriteLine($"[LOI] Khong tim thay thu muc: {targetDir}");
    return 1;
}

// Buoc 1: Nhan dien stack co ban (se mo rong doc tu profiles/*.yaml)
var csprojFiles = Directory.GetFiles(targetDir, "*.csproj", SearchOption.AllDirectories);
var phpFiles = Directory.GetFiles(targetDir, "*.php", SearchOption.AllDirectories);

if (csprojFiles.Length > 0)
{
    Console.WriteLine($"[OK] Phat hien du an .NET ({csprojFiles.Length} file .csproj) -> Ho so goi y: profiles/aspnet-mvc.yaml");
}
else if (phpFiles.Length > 0)
{
    Console.WriteLine($"[OK] Phat hien du an PHP ({phpFiles.Length} file .php) -> Ho so goi y: profiles/php.yaml");
}
else
{
    Console.WriteLine("[CANH BAO] Chua khop ho so co san. Can chon thu cong hoac nho AI soan ho so moi.");
}

Console.WriteLine("TODO: Chen khung chat, sinh endpoint token, hien diff cho nguoi dung duyet.");
return 0;
