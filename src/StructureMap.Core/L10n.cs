using System.Globalization;
using System.Text;

namespace StructureMap.Core;

public static class L10n
{
    private static readonly Lazy<Dictionary<string,(string En,string Ja)>> Catalog = new(Read);
    public static string Language { get; private set; } = Resolve(CultureInfo.CurrentUICulture.Name);
    public static string Resolve(string? name) => name?.Split('-', '_')[0].ToLowerInvariant() switch
    {
        "zh" => "zh-CN", "ja" => "ja-JP", _ => "en-US"
    };

    public static void Select(string name)
    {
        Language = Resolve(name);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(Language);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
    }

    public static string T(string key) => Language=="zh-CN" || !Catalog.Value.TryGetValue(key,out var row)
        ? key : Language=="ja-JP" ? row.Ja : row.En;

    public static string F(string key,params object?[] values) => string.Format(CultureInfo.CurrentCulture,T(key),values);

    private static Dictionary<string,(string,string)> Read()
    {
        using var source=typeof(L10n).Assembly.GetManifestResourceStream("StructureMap.Strings.tsv")
            ?? throw new InvalidOperationException("Missing StructureMap.Strings.tsv.");
        using var reader=new StreamReader(source,Encoding.UTF8);
        var rows=new Dictionary<string,(string,string)>(StringComparer.Ordinal);
        while(reader.ReadLine() is { } line)
        {
            if(line.Length==0 || line.StartsWith("# ",StringComparison.Ordinal)) continue;
            var cells=line.Split('\t');
            if(cells.Length!=3 || cells.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("Invalid localization row.");
            string Decode(string value)=>value.Replace("\\n","\n",StringComparison.Ordinal);
            rows.Add(Decode(cells[0]),(Decode(cells[1]),Decode(cells[2])));
        }
        return rows;
    }
}
