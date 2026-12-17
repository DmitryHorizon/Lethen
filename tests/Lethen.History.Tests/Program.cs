using System.Text;
using Lethen.Core;
internal static class Program
{
    private static int _passed;
    private static ClipboardSnapshot Text(string value)=>new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(value+"\0")}});
    private static ClipboardSnapshot Rich(string name,string value)=>new(2,null,new Dictionary<string,byte[]>{{name,Encoding.UTF8.GetBytes(value)}});
    private static void Check(bool value,string name){if(!value)throw new Exception(name);_passed++;Console.WriteLine("PASS "+name);}
    private static int Main()
    {
        try {
            using var store=new MemoryHistoryStore();
            Check(store.Add(Text("A normal copied sentence 😀")),"Unicode capture");
            Check(store.Find("COPIED").Count==1,"case-insensitive search");
            var id=store.Entries[0].Id;
            store.TogglePin(id);store.Add(Text("A normal copied sentence 😀"));
            Check(store.Entries.Count==1 && store.Entries[0].Id==id && store.Entries[0].IsPinned,"duplicate preserves ID and pin");
            store.Add(Text("Other"));store.Clear();
            Check(store.Entries.Count==1&&store.Entries[0].IsPinned,"clear preserves pin");
            store.Clear(true);Check(store.Entries.Count==1,"even explicit clear cannot remove a pinned entry");store.TogglePin(id);store.Clear(true);Check(store.Entries.Count==0,"unpin then clear removes the entry");
            store.ConfigureSecurity(new AppSettings {SensitiveMode=SensitiveHistoryMode.Skip});
            string synthetic="sk-"+new string('A',32);
            Check(!store.Add(Text(synthetic)),"known synthetic API key excluded");
            Check(!store.Add(Text("-----BEGIN OPENSSH PRIVATE KEY-----\nsynthetic\n-----END OPENSSH PRIVATE KEY-----")),"private key excluded");
            Check(!store.Add(Text("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzeW50aGV0aWMifQ.c3ludGhldGljU2lnbmF0dXJl")),"synthetic JWT excluded");
            Check(!store.Add(Rich("HTML Format","<b>sk-</b>"+new string('A',32))),"HTML split token excluded");
            Check(!store.Add(Rich("HTML Format","&#115;&#107;&#45;"+new string('A',32))),"HTML entity token excluded");
            Check(!store.Add(Rich("HTML Format","<a href='https://example.invalid/?api_key="+new string('A',32)+"'>link</a>")),"HTML attribute secret excluded");
            Check(!store.Add(Rich("HTML Format","<!--"+synthetic+"--><b>ordinary</b>")),"HTML comment secret excluded");
            Check(!store.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("ordinary")},{"HTML Format",Encoding.UTF8.GetBytes("<b>"+synthetic+"</b>")}})),"alternate rich payload secret excluded");
            Check(!store.Add(Rich("Rich Text Format",@"{\rtf1 \'73\'6b\'2d"+new string('A',32)+"}")),"RTF hex token excluded");
            Check(!store.Add(Rich("Rich Text Format",@"{\rtf1 \u115?\u107?\u45?"+new string('A',32)+"}")),"RTF unicode token excluded");
            Check(!store.Add(Rich("Rich Text Format",@"{\rtf1 sk-{\*\comment ignored group}"+new string('A',32)+"}")),"RTF hidden destination cannot split secret");
            Check(!store.Add(new(1,null,new Dictionary<string,byte[]>{{"Unknown",new byte[]{1}}})),"unknown format excluded");
            Check(!store.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",new byte[]{1}}})),"malformed Unicode excluded");
            Check(!store.Add(Rich("Rich Text Format",@"{\rtf1\bin10 synthetic}")),"binary RTF excluded");
            Check(store.Add(Rich("Rich Text Format",@"{\rtf1 plain \b bold\b0 text}")),"ordinary RTF accepted");
            Check(store.Add(Text("https://example.invalid/path"))&&store.Entries[0].Kind=="Url","URL classified offline");
            store.Clear(true);
            store.Add(Text("Mutation check"));var exposed=store.Entries[0].Formats["UnicodeText"];exposed[0]=0;
            Check(store.Entries[0].Formats["UnicodeText"][0]!=0,"returned payload cannot mutate storage");
            var incoming=Text("Caller mutation");store.Add(incoming);incoming.Formats["UnicodeText"][0]=0;
            Check(store.Entries[0].Text=="Caller mutation"&&store.Entries[0].Formats["UnicodeText"][0]!=0,"incoming snapshot copied");
            using var exclusions=new MemoryHistoryStore([@"C:\Apps\Excluded.exe"]);
            Check(!exclusions.Add(Text("Excluded") with{SourcePath=@"c:\apps\excluded.exe"}),"normalized source exclusion");
            exclusions.SetExcludedApplications([]);
            Check(exclusions.Add(Text("Allowed") with{SourcePath=@"C:\Apps\Excluded.exe"}),"live exclusions update");
            using var many=new MemoryHistoryStore();
            for(int i=0;i<MemoryHistoryStore.MaximumEntries;i++){many.Add(Text("Item "+i));many.TogglePin(many.Entries[0].Id);}
            Check(!many.Add(Text("Over pin cap"))&&many.Entries.Count==500,"pinned-full admission is atomic");
            many.SetPinned(many.Entries.Select(x=>x.Id),false);many.Clear(true);
            for(int i=0;i<501;i++)many.Add(Text("Item "+i));
            Check(many.Entries.Count==500&&many.Find("Item 0").Count==0,"entry limit evicts oldest unpinned");
            Check(!many.Add(new(1,null,new Dictionary<string,byte[]>{{"PNG",new byte[MemoryHistoryStore.MaximumItemBytes+1]}})),"oversized item rejected");
            using var bounded=new MemoryHistoryStore();
            for(int i=0;i<5;i++){var blob=new byte[MemoryHistoryStore.MaximumItemBytes];blob[0]=(byte)i;bounded.Add(new(1,null,new Dictionary<string,byte[]>{{"PNG",blob}}));}
            Check(bounded.Entries.Sum(x=>x.ByteCount)<=MemoryHistoryStore.MaximumBytes,"aggregate payload budget");
            using var chronological=new MemoryHistoryStore();
            chronological.Add(Text("Earlier sample"));
            var earlier=chronological.Entries[0];
            var originalTime=earlier.LastSeenUtc;
            chronological.Add(Text("Later sample"));
            chronological.Add(Text("Earlier sample"));
            Check(chronological.Entries.Count==2 && chronological.Entries[0].Id==earlier.Id &&
                earlier.LastSeenUtc>originalTime,"repeat copy refreshes the original record");
            var later=chronological.Entries[1];
            chronological.RecordCopy(later);
            Check(chronological.Entries[0]==later&&chronological.Entries.Count==2,"explicit copy promotes without duplication");
            Check(PotentialPasswordClassifier.IsPotentialPassword("DemoVaultPass4829"),"mixed case/digits heuristic");
            Check(PotentialPasswordClassifier.IsPotentialPassword("q@T#!mR$8731"),"symbol password heuristic");
            Check(!PotentialPasswordClassifier.IsPotentialPassword("A normal copied sentence") &&
                !PotentialPasswordClassifier.IsPotentialPassword("https://example.invalid/Build2026") &&
                !PotentialPasswordClassifier.IsPotentialPassword(@"C:\Examples\Build2026.png"),"heuristic skips prose URLs and paths");
            // This is an intentional example of a false positive, not a claim of perfect detection.
            Check(PotentialPasswordClassifier.IsPotentialPassword("BuildVersion2026"),"documented possible false positive");
            Check(!PotentialPasswordClassifier.IsPotentialPassword("ordinarylowercase"),"documented possible missed lowercase password");
            using var ordinary=new MemoryHistoryStore();
            Check(ordinary.Add(Text("BuildVersion2026")) && ordinary.Add(Text(synthetic)),
                "ordinary default accepts order-like text and recognized secret patterns");
            Check(ordinary.PurgeExpired(DateTimeOffset.UtcNow.AddDays(1))==0 &&
                ordinary.Entries.All(entry=>entry.ExpiresAtUtc is null),
                "ordinary mode leaves sensitive expiry disabled");
            using var securityStore=new MemoryHistoryStore();
            securityStore.ConfigureSecurity(new AppSettings {SensitiveMode=SensitiveHistoryMode.Skip});
            Check(!securityStore.Add(Text("DemoVaultPass4829")),"potential password rejected in Skip mode");
            securityStore.ConfigureSecurity(new AppSettings {SensitiveMode=SensitiveHistoryMode.Skip,DetectPotentialPasswords=false});
            Check(securityStore.Add(Text("DemoVaultPass4829")),"heuristic can be disabled");
            Check(!securityStore.Add(Text(synthetic)),"known secrets still rejected when heuristic disabled");
            securityStore.Clear(true);
            securityStore.ConfigureSecurity(new AppSettings {SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=30});
            Check(securityStore.Add(Text("DemoVaultPass4829")),"explicit sensitive history opt-in");
            var sensitiveEntry=securityStore.Entries.Single();
            securityStore.TogglePin(sensitiveEntry.Id);
            var expires=sensitiveEntry.ExpiresAtUtc;
            securityStore.Add(Text("DemoVaultPass4829"));
            Check(sensitiveEntry.IsSensitive && expires is not null && sensitiveEntry.ExpiresAtUtc==expires,
                "sensitive duplicate does not extend expiry");
            Check(securityStore.PurgeExpired(expires!.Value.AddMilliseconds(-1))==0,"secret retained until expiry");
            Check(securityStore.PurgeExpired(expires.Value)==0&&securityStore.Entries.Count==1,"explicit pin prevents sensitive expiry");
            securityStore.TogglePin(sensitiveEntry.Id);
            Check(securityStore.PurgeExpired(expires.Value)==1&&securityStore.Entries.Count==0,"unpinning restores original sensitive deadline");
            Check(new AppSettings {SensitiveHistorySeconds=0}.Normalize().SensitiveHistorySeconds==5 &&
                new AppSettings {SensitiveHistorySeconds=999}.Normalize().SensitiveHistorySeconds==300,"sensitive TTL settings bounded");
            var managers=new CapturePolicy([],true);
            Check(managers.IsExcluded(@"C:\Example\Bitwarden.exe") &&
                managers.IsExcluded(@"C:\Example\1Password.exe") &&
                managers.IsExcluded(@"C:\Example\KeePassXC.exe"),"password manager preset filenames");
            Check(!new CapturePolicy([],false).IsExcluded(@"C:\Example\Bitwarden.exe"),
                "password manager preset can be disabled");
            Check(new CapturePolicy([@"C:\Example\Bitwarden.exe"],false).IsExcluded(@"C:\Example\Bitwarden.exe"),
                "manual exclusion remains independent");
            store.Dispose();Check(store.Entries.Count==0&&!store.Add(Text("After dispose")),"dispose clears and rejects");
            Console.WriteLine($"Results: {_passed} passed, 0 failed. Synthetic values only.");return 0;
        }
        catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}

