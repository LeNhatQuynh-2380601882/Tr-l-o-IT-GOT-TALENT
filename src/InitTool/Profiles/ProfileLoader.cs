using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace InitTool.Profiles;

public static class ProfileLoader
{
    /// <summary>Doc *.yaml trong thu muc ho so va tu-sinh/*.yaml (ho so do AI soan). File YAML hong bi bo qua.</summary>
    public static IReadOnlyList<Profile> LoadAll(string profilesDir)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();

        var files = new List<string>();
        if (Directory.Exists(profilesDir))
            files.AddRange(Directory.GetFiles(profilesDir, "*.yaml", SearchOption.TopDirectoryOnly));
        var generated = Path.Combine(profilesDir, "tu-sinh");
        if (Directory.Exists(generated))
            files.AddRange(Directory.GetFiles(generated, "*.yaml", SearchOption.TopDirectoryOnly));

        files.Sort(StringComparer.OrdinalIgnoreCase);

        var profiles = new List<Profile>();
        foreach (var file in files)
        {
            try
            {
                var profile = deserializer.Deserialize<Profile>(File.ReadAllText(file));
                if (profile is not null && profile.Ten.Length > 0) profiles.Add(profile);
            }
            catch (YamlException)
            {
                // ho so hong: bo qua, khong lam sap cong cu
            }
        }
        return profiles;
    }
}
