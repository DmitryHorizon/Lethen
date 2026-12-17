using System.IO;
using System.Text.Json;
using System.Windows;
namespace Lethen.App.Services;
public sealed record LocalSymbol(string Id,string Value,string Russian,string English,string Group);
public static class LocalSymbolCatalog
{
 private static readonly IReadOnlyDictionary<string,Lazy<IReadOnlyList<LocalSymbol>>> Catalog=new Dictionary<string,Lazy<IReadOnlyList<LocalSymbol>>> {
  ["emoji"]=new(()=>Read("Emoji")),["symbols"]=new(()=>Read("Symbols"))
 };
 private static IReadOnlyList<LocalSymbol> Read(string folder)
 {
  var resource=Application.GetResourceStream(new Uri($"/Lethen;component/Assets/{folder}/catalog.json",UriKind.Relative))??throw new InvalidDataException("Missing local catalog");
  using var stream=resource.Stream;
  var entries=JsonSerializer.Deserialize<LocalSymbol[]>(stream)??throw new InvalidDataException("Invalid local catalog");
  if(entries.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=entries.Length||entries.Any(x=>string.IsNullOrWhiteSpace(x.Value)))throw new InvalidDataException("Invalid catalog identity");
  return Array.AsReadOnly(entries);
 }
 public static IReadOnlyList<LocalSymbol> Get(string kind)=>Catalog.TryGetValue(kind,out var lazy)?lazy.Value:Array.Empty<LocalSymbol>();
}
