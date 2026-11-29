global using UiStrings = StructureMap.Core.L10n;

using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using StructureMap.Core;

namespace StructureMap;

[MarkupExtensionReturnType(typeof(string))]
public sealed class UiTextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L10n.T(key);
}

internal static class UiLanguage
{
    private static readonly (string Key,string Name)[] Choices = [("en-US","English"),("ja-JP","日本語"),("zh-CN","简体中文")];
    private static readonly string SystemLanguage = L10n.Resolve(CultureInfo.CurrentUICulture.Name);
    private static string PreferencePath => Path.Combine(AppContext.BaseDirectory,"StructureMap.language");
    internal static string FontName => L10n.Language switch
    { "ja-JP"=>"Yu Gothic UI", "zh-CN"=>"Microsoft YaHei UI", _=>"Segoe UI" };
    internal static FontFamily Font => new(FontName);

    internal static void Load()
    {
        string? saved=null;
        try { if (File.Exists(PreferencePath)) saved=File.ReadAllText(PreferencePath,Encoding.UTF8).Trim(); }
        catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        var cli=Environment.GetEnvironmentVariable("STRUCTUREMAP_LANGUAGE");
        L10n.Select(Choices.Any(x=>x.Key==cli) ? cli! : Choices.Any(x=>x.Key==saved) ? saved! : SystemLanguage);
    }

    internal static void ShowMenu(Button anchor,Window owner,Action<string>? reopenPicker=null)
    {
        var menu=new ContextMenu { PlacementTarget=anchor, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach(var (key,name) in Choices)
        {
            var item=new MenuItem { Header=name, IsCheckable=true, IsChecked=key==L10n.Language };
            item.Click+=(_,_) =>
            {
                if(key==L10n.Language) return;
                try { File.WriteAllText(PreferencePath,key+"\n",new UTF8Encoding(false)); }
                catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(owner,L10n.T("无法保存语言设置，请确认解压目录可写。"),L10n.T("语言"),MessageBoxButton.OK,MessageBoxImage.Warning);
                    return;
                }
                if(reopenPicker is not null) { L10n.Select(key); reopenPicker(key); }
                else
                {
                    MessageBox.Show(owner,L10n.T("语言已保存。关闭并重新打开 StructureMap 后生效，当前图稿不会关闭。"),
                        L10n.T("语言"),MessageBoxButton.OK,MessageBoxImage.Information);
                }
            };
            menu.Items.Add(item);
        }
        anchor.ContextMenu=menu;
        menu.IsOpen=true;
    }
}
