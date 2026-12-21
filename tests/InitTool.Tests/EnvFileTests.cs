using System.Text;
using InitTool.Ai;
using InitTool.Env;

namespace InitTool.Tests;

public class EnvFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("envtest").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string content)
    {
        var path = Path.Combine(_dir, ".env");
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(content));
        return path;
    }

    [Fact]
    public void EnvFile_preserves_crlf_comments_and_appends_missing_key()
    {
        var path = Write("# Cau hinh he thong - tieng Viet co dau\r\nDB_PASSWORD=abc\r\n\r\nALLOWED_ORIGINS=http://a\r\n");
        var env = EnvFile.Load(path);

        env.Set("AI_MODEL", "llama3");
        env.Set("DB_PASSWORD", "xyz");
        env.Save();

        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal(
            "# Cau hinh he thong - tieng Viet co dau\r\nDB_PASSWORD=xyz\r\n\r\nALLOWED_ORIGINS=http://a\r\nAI_MODEL=llama3\r\n",
            new UTF8Encoding(false).GetString(bytes));
        Assert.Equal("xyz", EnvFile.Load(path).Get("DB_PASSWORD"));
        Assert.Null(EnvFile.Load(path).Get("KHONG_CO"));
    }

    [Fact]
    public void EnvFile_keeps_lf_and_unchanged_file_is_not_rewritten()
    {
        var path = Write("A=1\n# ghi chu\nB=2\n");
        var env = EnvFile.Load(path);
        env.Set("A", "1");
        env.Save();
        Assert.Equal("A=1\n# ghi chu\nB=2\n", File.ReadAllText(path));

        env.Set("C", "3");
        env.Save();
        Assert.Equal("A=1\n# ghi chu\nB=2\nC=3\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_missing_file_is_created_with_key()
    {
        var path = Path.Combine(_dir, "moi.env");
        var env = EnvFile.Load(path);
        env.Set("X", "y");
        env.Save();
        Assert.Equal("X=y\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_commented_key_is_not_matched()
    {
        var path = Write("# AI_MODEL=old\n");
        var env = EnvFile.Load(path);
        Assert.Null(env.Get("AI_MODEL"));
        env.Set("AI_MODEL", "new");
        env.Save();
        Assert.Equal("# AI_MODEL=old\nAI_MODEL=new\n", File.ReadAllText(path));
    }

    [Fact]
    public void EnvFile_list_add_remove()
    {
        var path = Write("ALLOWED_ORIGINS=http://a\r\n");
        var env = EnvFile.Load(path);

        env.AddToList("ALLOWED_ORIGINS", "http://b");
        Assert.Equal("http://a,http://b", env.Get("ALLOWED_ORIGINS"));
        env.AddToList("ALLOWED_ORIGINS", "http://b");
        Assert.Equal("http://a,http://b", env.Get("ALLOWED_ORIGINS"));

        env.RemoveFromList("ALLOWED_ORIGINS", "http://a");
        Assert.Equal("http://b", env.Get("ALLOWED_ORIGINS"));

        env.AddToList("JWT_SITE_KEYS", "ma1:khoa1");
        env.AddToList("JWT_SITE_KEYS", "ma2:khoa2");
        env.RemoveFromListByPrefix("JWT_SITE_KEYS", "ma1:");
        Assert.Equal("ma2:khoa2", env.Get("JWT_SITE_KEYS"));

        env.RemoveFromList("KHONG_CO", "x"); // khong tao khoa moi
        env.Save();
        Assert.Equal("ALLOWED_ORIGINS=http://b\r\nJWT_SITE_KEYS=ma2:khoa2\r\n", File.ReadAllText(path));
    }

    [Fact]
    public void AiSettings_legacy_gemini()
    {
        var env = EnvFile.Load(Write("GEMINI_API_KEY=k\nGEMINI_MODEL=m\n"));
        var s = AiSettings.FromEnv(env);

        Assert.NotNull(s);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai/", s!.BaseUrl);
        Assert.Equal("m", s.Model);
        Assert.Equal("k", s.ApiKey);
        Assert.Equal("Google Gemini", s.ProviderName);
    }

    [Fact]
    public void AiSettings_legacy_gemini_default_model_and_none()
    {
        Assert.Equal("gemini-flash-lite-latest", AiSettings.FromEnv(EnvFile.Load(Write("GEMINI_API_KEY=k\nGEMINI_MODEL=\n")))!.Model);
        Assert.Null(AiSettings.FromEnv(EnvFile.Load(Write("OTHER=1\n"))));
    }

    [Fact]
    public void AiSettings_ai_vars_win_and_ollama_host_becomes_localhost()
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write(
            "GEMINI_API_KEY=k\nAI_BASE_URL=http://host.docker.internal:11434/v1\nAI_MODEL=llama3\nAI_API_KEY=\n")))!;
        Assert.Equal("http://localhost:11434/v1", s.BaseUrl);
        Assert.Equal("llama3", s.Model);
        Assert.Null(s.ApiKey);
        Assert.Equal("Ollama (chạy trên máy)", s.ProviderName);
    }

    // ---------- E4: gia tri bao trong nhay ----------

    [Fact]
    public void AddToList_on_quoted_value_unquotes_and_appends()
    {
        var path = Write("ALLOWED_ORIGINS=\"http://a, http://b\"\n");
        var env = EnvFile.Load(path);

        env.AddToList("ALLOWED_ORIGINS", "http://c");
        env.AddToList("ALLOWED_ORIGINS", "http://a"); // da co (trong nhay) => khong them lan nua
        env.Save();

        Assert.Equal("ALLOWED_ORIGINS=http://a,http://b,http://c\n", File.ReadAllText(path));
    }

    [Fact]
    public void RemoveFromList_and_prefix_on_quoted_values()
    {
        var path = Write("ALLOWED_ORIGINS=\"http://a,http://site\"\nJWT_SITE_KEYS='a:k1,is014:k2'\n");
        var env = EnvFile.Load(path);

        Assert.True(env.ListContains("ALLOWED_ORIGINS", "http://site"));
        env.RemoveFromList("ALLOWED_ORIGINS", "http://site");
        env.RemoveFromListByPrefix("JWT_SITE_KEYS", "is014:");
        env.Save();

        Assert.Equal("ALLOWED_ORIGINS=http://a\nJWT_SITE_KEYS=a:k1\n", File.ReadAllText(path));
    }

    [Fact]
    public void GetValue_unquotes_single_or_double_quotes_only_when_matching()
    {
        var env = EnvFile.Load(Write("A=\"x\"\nB='y'\nC=\"z'\nD= w \n"));
        Assert.Equal("x", env.GetValue("A"));
        Assert.Equal("y", env.GetValue("B"));
        Assert.Equal("\"z'", env.GetValue("C"));
        Assert.Equal("w", env.GetValue("D"));
        Assert.Null(env.GetValue("E"));
    }

    [Fact]
    public void AiSettings_reads_quoted_values()
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write(
            "AI_BASE_URL=\"https://api.groq.com/openai/v1\"\nAI_MODEL='llama-3.3'\nAI_API_KEY=\"k1\"\n")))!;
        Assert.Equal("https://api.groq.com/openai/v1", s.BaseUrl);
        Assert.Equal("llama-3.3", s.Model);
        Assert.Equal("k1", s.ApiKey);
        Assert.Equal("Groq", s.ProviderName);

        var g = AiSettings.FromEnv(EnvFile.Load(Write("GEMINI_API_KEY=\"gk\"\nGEMINI_MODEL='gm'\n")))!;
        Assert.Equal("gk", g.ApiKey);
        Assert.Equal("gm", g.Model);
    }

    // ---------- E3: Ollama tren may chi khi cong 11434 VA may chu cuc bo ----------

    [Theory]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("http://host.docker.internal:11434/v1", true)]
    [InlineData("http://192.168.1.20:11434/v1", true)]
    [InlineData("https://api.example.com:11434/v1", false)]
    [InlineData("https://11434.example.com/v1", false)]
    [InlineData("https://ai.example.com/v1?port=11434", false)]
    [InlineData("http://8.8.8.8:11434/v1", false)]
    [InlineData("http://localhost:8080/v1", false)]
    public void AiSettings_local_only_with_port_11434_and_local_host(string url, bool local)
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write($"AI_BASE_URL={url}\nAI_MODEL=m\n")))!;
        Assert.Equal(local, s.ProviderName == "Ollama (chạy trên máy)");
        Assert.Equal(local, AiSettings.IsLocalUrl(url));
    }

    [Theory]
    [InlineData("https://api.groq.com/openai/v1", "Groq")]
    [InlineData("https://openrouter.ai/api/v1", "OpenRouter")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai/", "Google Gemini")]
    [InlineData("https://api.example.org/v1", "api.example.org")]
    public void AiSettings_provider_names(string url, string expected)
    {
        var s = AiSettings.FromEnv(EnvFile.Load(Write($"AI_BASE_URL={url}\nAI_MODEL=m\nAI_API_KEY=k\n")))!;
        Assert.Equal(expected, s.ProviderName);
    }
}
