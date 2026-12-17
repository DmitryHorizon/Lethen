using System.Windows;
namespace Lethen.App.Services;

public sealed class Localization
{
    private ResourceDictionary? _dictionary;
    public string Language { get; private set; } = "ru";
    public string this[string key] => Application.Current.TryFindResource(key) as string ?? key;
    public void Apply(string language)
    {
        var next = new ResourceDictionary { Source = new Uri($"/Lethen;component/Resources/Strings.{language}.xaml", UriKind.Relative) };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (_dictionary is not null) merged.Remove(_dictionary);
        merged.Add(next);
        _dictionary = next;
        Language = language;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language == "ru" ? "ru-RU" : "en-US");
        System.Globalization.CultureInfo.CurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentUICulture = culture;
    }
}

