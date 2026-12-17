using System.Windows.Media;
using Lethen.App.ViewModels;

namespace Lethen.App.Services;

public sealed record CollectionBuiltin(string Id,string Russian,string English);
public static class CollectionIconAssets
{
    public static IReadOnlyList<CollectionBuiltin> Builtins {get;}=Array.AsReadOnly(new[]{
        new CollectionBuiltin("folder","Папка","Folder"),new("work","Работа","Work"),new("home","Дом","Home"),new("person","Личное","Personal"),
        new("star","Избранное","Favorites"),new("heart","Здоровье","Health"),new("book","Книга","Book"),new("education","Учёба","Education"),
        new("code","Код","Code"),new("terminal","Команды","Commands"),new("palette","Дизайн","Design"),new("image","Изображения","Images"),
        new("camera","Фото","Photos"),new("music","Музыка","Music"),new("video","Видео","Video"),new("game","Игры","Games"),
        new("plane","Путешествия","Travel"),new("shopping","Покупки","Shopping"),new("wallet","Финансы","Finance"),new("idea","Идеи","Ideas"),
        new("note","Заметки","Notes"),new("coffee","Отдых","Break"),new("tools","Инструменты","Tools"),new("archive","Архив","Archive")});
    private static readonly Lazy<IReadOnlyDictionary<string,SymbolTile>> Emoji=new(()=>LocalSymbolCatalog.Get("emoji").ToDictionary(x=>"emoji:"+x.Id,x=>new SymbolTile(x,x.Russian,false,true)));
    public static ImageSource? Image(string id)=>Emoji.Value.TryGetValue(id,out var tile)?tile.Preview:null;
    public static string BuiltinId(string? id)=>Builtins.FirstOrDefault(x=>x.Id==id)?.Id??Builtins[0].Id;
    public static bool Exists(string id)=>Builtins.Any(x=>x.Id==id)||id.StartsWith("emoji:",StringComparison.Ordinal)&&Emoji.Value.ContainsKey(id);
}
