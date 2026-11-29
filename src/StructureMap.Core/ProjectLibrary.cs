namespace StructureMap.Core;

public sealed record StoredProject(string Path, string Title, DateTime SavedAt)
{
    public string Caption => $"{Title}  ·  {SavedAt:yyyy-MM-dd HH:mm}";
}

public sealed class ProjectLibrary(string applicationDirectory)
{
    public string Root { get; } = Path.Combine(Path.GetFullPath(applicationDirectory),"项目库");
    public string ExportRoot { get; } = Path.Combine(Path.GetFullPath(applicationDirectory),"导出");

    public bool Manages(string path)
    {
        var full = Path.GetFullPath(path);
        return string.Equals(Path.GetDirectoryName(full),Root,StringComparison.OrdinalIgnoreCase)
             && string.Equals(Path.GetExtension(full),".structmap",StringComparison.OrdinalIgnoreCase);
    }

    public string Save(DiagramDocument project, string? current = null)
    {
        Directory.CreateDirectory(Root);
        if (current is not null && !Manages(current)) throw new InvalidOperationException(L10n.T("不能覆盖项目库以外的文件。"));
        var path = current ?? Path.Combine(Root,$"{SafeSegment(project.Title)}-{Guid.NewGuid():N}.structmap");
        DocumentFile.Write(path,project);
        return path;
    }

    public IReadOnlyList<StoredProject> List()
    {
        if (!Directory.Exists(Root)) return [];
        return Directory.EnumerateFiles(Root,"*.structmap",SearchOption.TopDirectoryOnly)
            .Where(Manages).Select(path =>
            {
                var time = File.GetLastWriteTime(path);
                try { return new StoredProject(path,DocumentFile.Read(path).Title,time); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                    System.Text.Json.JsonException or InvalidDataException)
                {
                    return new StoredProject(path,L10n.T("无法读取")+" · "+Path.GetFileNameWithoutExtension(path),time);
                }
            }).OrderByDescending(x=>x.SavedAt).ThenBy(x=>x.Title,StringComparer.CurrentCulture).ToArray();
    }

    public void Delete(string path)
    {
        if (!Manages(path)) throw new InvalidOperationException(L10n.T("不能删除项目库以外的文件。"));
        File.Delete(path);
    }

    public string NewExportFolder(string title)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var path = Path.Combine(ExportRoot,$"{SafeSegment(title)}_{DateTime.Now:yyyyMMdd-HHmmss}_{id}");
        return Directory.CreateDirectory(path).FullName;
    }

    public static string SafeSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(value.Take(68).Select(c => invalid.Contains(c) ? '_' : c)).Trim(' ','.');
        if (name.Length != 0 && char.IsHighSurrogate(name[^1])) name = name[..^1];
        return string.IsNullOrWhiteSpace(name) ? "结构图" : name;
    }
}
