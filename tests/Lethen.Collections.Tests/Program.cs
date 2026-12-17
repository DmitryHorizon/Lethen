using System.Text;
using Lethen.Core;

internal static class Program
{
    private static int _passed;
    private static ClipboardSnapshot Text(string value)=>new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(value+"\0")}});
    private static void Check(bool condition,string label){if(!condition)throw new Exception(label);_passed++;Console.WriteLine("PASS "+label);}
    private static void Throws<T>(Action action,string label)where T:Exception
    {
        try{action();}catch(T){Check(true,label);return;}throw new Exception(label);
    }
    private static bool ValidateArchivedText(IReadOnlyDictionary<string,byte[]> formats,out string text,out string kind)
    {
        text="";kind="Text";
        foreach(var pair in formats){
            if(!ClipboardText.TryExtract(pair.Key,pair.Value,out var parsed))return false;
            if(pair.Key=="UnicodeText"||text.Length==0)text=parsed;
        }
        return true;
    }
    private static void CheckArchives()
    {
        using var original=new MemoryHistoryStore();original.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary});
        original.Add(Text("ordinary session entry must stay private"));var transient=original.Entries[0];
        original.Add(Text("pinned ordinary bookmark"));var pinned=original.Entries[0];original.TogglePin(pinned.Id);
        original.Add(Text("ThisIsMyPass594o7"));var secret=original.Entries[0];
        var group=original.CreateCollection("Work");original.SetCollectionMembership(secret.Id,group.Id,true);
        var empty=original.CreateCollection("Empty persistent collection");
        original.RecordCopy(transient);
        using(var reload=new MemoryHistoryStore())
        {
            var snapshot=original.ExportArchive(new HashSet<Guid>{transient.Id},true,7);
            reload.RestoreArchive(snapshot,true,7,ValidateArchivedText);
            Check(reload.Entries[0].Id==transient.Id&&reload.Entries[0].LastSeenUtc==transient.LastSeenUtc,"Copy time and promoted position survive restart");
        }
        var archive=original.ExportArchive(new HashSet<Guid>(),false,0);
        Check(archive.Entries.Select(x=>x.Id).ToHashSet().SetEquals([pinned.Id,secret.Id])&&archive.Collections.Count==2,"session export persists explicit pins, collection records and empty collection definitions only");
        Check(archive.Entries.Single(x=>x.Id==secret.Id).IsSensitive&&archive.Entries.Single(x=>x.Id==secret.Id).ExpiresAtUtc==secret.ExpiresAtUtc,"sensitive bookmark retains classification and original deadline");
        archive.Entries.Single(x=>x.Id==pinned.Id).Formats["UnicodeText"][0]=0;
        Check(original.Entries.Single(x=>x.Id==pinned.Id).Text==pinned.Text,"archive payload cannot mutate live history");
        Check(original.Move(pinned.Id,secret.Id,after:false),"explicit reorder of pinned bookmarks");
        archive=original.ExportArchive(new HashSet<Guid>(),true,0);
        using var restored=new MemoryHistoryStore();int changes=0;restored.Changed+=()=>changes++;
        var ids=restored.RestoreArchive(archive,true,0,ValidateArchivedText);
        Check(ids.SetEquals([pinned.Id,secret.Id])&&changes==1&&restored.Collections.Any(c=>c.Id==empty.Id),"restart restores bookmarks and empty collections even in session mode");
        Check(restored.Entries.Select(entry=>entry.Id).SequenceEqual([pinned.Id,secret.Id]),
            "archive restore preserves the manual order");
        var restoredSecret=restored.Entries.Single(x=>x.Id==secret.Id);
        Check(restoredSecret.IsSensitive&&restoredSecret.IsProtected&&restoredSecret.ExpiresAtUtc==secret.ExpiresAtUtc,"password survives restart with its original metadata");
        restored.ConfigureSecurity(new AppSettings {SensitiveMode=SensitiveHistoryMode.Temporary});
        restored.PurgeExpired(DateTimeOffset.UtcNow.AddYears(1));restored.PurgeRetention(1,DateTimeOffset.UtcNow.AddYears(1));restored.Clear();
        Check(restored.Entries.Count==2,"automatic policy, both timers and clear preserve explicit bookmarks");
        restored.SetCollectionMembership(secret.Id,group.Id,false);restored.PurgeExpired(secret.ExpiresAtUtc!.Value.AddSeconds(1));
        Check(restored.Entries.Single().Id==pinned.Id,"removing the last collection restores the original sensitive deadline");
        Check(restored.RestoreArchive(archive,true,0,ValidateArchivedText).Count==0,"restore never merges over a live session");
        var now=DateTimeOffset.UtcNow;
        var old=archive.Entries.Single(x=>x.Id==pinned.Id) with{CreatedUtc=now.AddDays(-60)};
        using var oldPin=new MemoryHistoryStore();oldPin.RestoreArchive(archive with{Entries=[old]},true,1,ValidateArchivedText,now);
        Check(oldPin.Entries.Single().Id==pinned.Id,"pinned bookmark bypasses ordinary retention without renewing its date");
        oldPin.TogglePin(pinned.Id);Check(oldPin.PurgeRetention(1,now)==1,"unpinning restores original age-based retention");
        using var rejected=new MemoryHistoryStore();
        var invalid=old with{CreatedUtc=now.AddDays(1)};
        Check(rejected.RestoreArchive(archive with{Entries=[invalid]},true,0,ValidateArchivedText,now).Count==0,"pinning cannot authorize invalid future timestamps");
        Throws<NotSupportedException>(()=>rejected.RestoreArchive(archive with{SchemaVersion=99},true,0,ValidateArchivedText),"unknown archive schema rejected");
        Throws<ArgumentOutOfRangeException>(()=>original.ExportArchive(new HashSet<Guid>(),true,2),"unsupported retention rejected");
        var malformed=old with{Formats=new Dictionary<string,byte[]>{{"PNG",[1,2]}}};
        using var malformedStore=new MemoryHistoryStore();Check(malformedStore.RestoreArchive(archive with{Entries=[malformed]},true,0,ValidateArchivedText).Count==0,"bookmark still requires payload validation");
        using var quota=new MemoryHistoryStore();var quotaCollection=quota.CreateCollection("Protected quota");
        for(int i=0;i<MemoryHistoryStore.MaximumEntries;i++){quota.Add(Text("quota ordinary note "+i));quota.SetCollectionMembership(quota.Entries[0].Id,quotaCollection.Id,true);}
        Check(!quota.Add(Text("no automatic eviction of bookmarks"))&&quota.Entries.Count==MemoryHistoryStore.MaximumEntries,"collection bookmarks cannot be evicted to admit a new capture");
        using var collectionLimit=new MemoryHistoryStore();
        for(int i=0;i<MemoryHistoryStore.MaximumCollections;i++)collectionLimit.CreateCollection("Collection "+i);
        Throws<InvalidOperationException>(()=>collectionLimit.CreateCollection("Over quota"),"collection quota remains bounded");
    }
    private static int Main()
    {
        try
        {
            CheckArchives();
            using(var icons=new MemoryHistoryStore()){
                var iconCollection=icons.CreateCollection("Original");icons.Add(Text("Icon fixture note"));var iconEntry=icons.Entries.Single();icons.SetCollectionMembership(iconEntry.Id,iconCollection.Id,true);
                int notifications=0;bool outside=true;icons.Changed+=()=>{notifications++;outside&=Task.Run(()=>icons.Collections.Count).Wait(TimeSpan.FromSeconds(2));};
                Check(icons.EditCollection(iconCollection.Id,"Renamed","emoji:e01")&&notifications==1,"name and icon edited atomically with one event");
                Check(outside&&icons.Collections.Single().Icon=="emoji:e01"&&iconEntry.CollectionIds.Contains(iconCollection.Id),"icon edit preserves membership and calls event outside lock");
                Check(icons.RenameCollection(iconCollection.Id,"Again")&&icons.Collections.Single().Icon=="emoji:e01","legacy rename preserves chosen icon");
                var archive=icons.ExportArchive(new HashSet<Guid>(),true,0);using var restored=new MemoryHistoryStore();restored.RestoreArchive(archive,true,0,ValidateArchivedText);
                Check(restored.Collections.Single().Icon=="emoji:e01"&&restored.Entries.Single().Id==iconEntry.Id,"archive restores icon without changing protected iconEntry");
                Throws<ArgumentException>(()=>icons.EditCollection(iconCollection.Id,"Unsafe","emoji:../../file"),"unsafe icon identifier rejected");
                Check(CollectionIcon.BuiltinIds.Count==24&&CollectionIcon.BuiltinIds.All(CollectionIcon.IsValid),"24 stable builtin icon IDs supported");
                Check(CollectionIcon.Normalize("unknown")=="folder"&&CollectionIcon.IsValid("emoji:e01"),"unknown icon fallback and bounded emoji identity");
            }
            using(var privacy=new MemoryHistoryStore()){
                privacy.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=30});
                privacy.Add(Text("ordinary note retained when privacy changes"));var ordinary=privacy.Entries[0];
                privacy.Add(Text("ThisIsMyPass594o7"));var privacySensitive=privacy.Entries[0];
                var privacyCollection=privacy.CreateCollection("Private fixtures");
                privacy.TogglePin(privacySensitive.Id);privacy.SetCollectionMembership(privacySensitive.Id,privacyCollection.Id,true);
                int notices=0;bool privacyOutsideLock=true;privacy.Changed+=()=>{
                    notices++;var read=Task.Run(()=>privacy.Collections.Count);privacyOutsideLock&=read.Wait(TimeSpan.FromSeconds(2));
                };
                privacy.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=10});
                var restricted=privacy.Entries.Single(x=>x.Id==privacySensitive.Id);
                Check(restricted.ExpiresAtUtc==privacySensitive.ExpiresAtUtc!.Value.AddSeconds(-20)&&notices==1,"reducing sensitive TTL shortens existing deadline from original start");
                Check(restricted.IsSensitive&&restricted.IsPinned&&restricted.CollectionIds.Contains(privacyCollection.Id)&&restricted.CreatedUtc==privacySensitive.CreatedUtc&&restricted.Text==privacySensitive.Text,"TTL restriction preserves identity, payload, chronology, pin and collections");
                Check(!ReferenceEquals(restricted,privacySensitive)&&privacySensitive.ExpiresAtUtc>restricted.ExpiresAtUtc,"privacy tightening replaces immutable snapshot without changing older reference");
                privacy.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=300});
                privacy.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=20});
                Check(ReferenceEquals(privacy.Entries.Single(x=>x.Id==privacySensitive.Id),restricted)&&notices==1,"increasing then reducing setting never extends an already shorter deadline");
                privacy.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Skip});
                Check(privacy.Entries.Count==2&&privacy.Entries.Any(x=>x.Id==ordinary.Id)&&privacy.Collections.Single().Id==privacyCollection.Id&&notices==1,"disabling temporary capture preserves previously authorized protected secrets");
                Check(privacyOutsideLock,"privacy-change callbacks run outside mutation lock");
            }
            using(var reclassify=new MemoryHistoryStore()){
                reclassify.ConfigureSecurity(new AppSettings{DetectPotentialPasswords=false});
                reclassify.Add(Text("ThisIsMyPass594o7"));
                reclassify.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("ordinary visible note\0")},{"HTML Format",Encoding.UTF8.GetBytes("<b>ThisIsMyPass594o7</b>")}},"ordinary visible note"));
                reclassify.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("another ordinary visible note\0")},{"Rich Text Format",Encoding.ASCII.GetBytes(@"{\rtf1 ThisIsMyPass594o7}")}},"another ordinary visible note"));
                reclassify.Add(Text("ordinary note kept after heuristic enabled"));var kept=reclassify.Entries[0];
                Check(reclassify.Entries.Count==4&&!reclassify.Entries.Any(x=>x.IsSensitive),"disabled heuristic admits synthetic plain and alternate rich password fixtures");
                int notices=0;reclassify.Changed+=()=>notices++;
                reclassify.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Skip});
                Check(reclassify.Entries.Single().Id==kept.Id&&notices==1,"enabling heuristic rechecks plain and all alternate rich text and removes matches atomically");
            }
            using(var temporaryReclassify=new MemoryHistoryStore()){
                temporaryReclassify.ConfigureSecurity(new AppSettings{DetectPotentialPasswords=false});
                temporaryReclassify.Add(Text("ThisIsMyPass594o7"));var beforePolicy=temporaryReclassify.Entries[0];
                temporaryReclassify.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=5});
                var after=temporaryReclassify.Entries.Single();
                Check(after.Id==beforePolicy.Id&&after.IsSensitive&&after.ExpiresAtUtc==beforePolicy.CreatedUtc.AddSeconds(5),"newly recognized existing password gets bounded TTL from original copy time");
                temporaryReclassify.ConfigureSecurity(new AppSettings{DetectPotentialPasswords=false,SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=300});
                Check(temporaryReclassify.Entries.Single().IsSensitive&&temporaryReclassify.Entries.Single().ExpiresAtUtc==after.ExpiresAtUtc,"disabling heuristic never removes sensitivity or extends its lifetime");
                temporaryReclassify.PurgeExpired(after.ExpiresAtUtc!.Value.AddMilliseconds(1));
                Check(temporaryReclassify.Entries.Count==0,"reclassified temporary password expires at restricted deadline");
            }
            using(var managed=new MemoryHistoryStore()){
                managed.Add(Text("first ordinary collection management note"));var first=managed.Entries[0];
                managed.Add(Text("second ordinary collection management note"));var second=managed.Entries[0];
                var work=managed.CreateCollection("Work");var study=managed.CreateCollection("Study");
                managed.SetCollectionMembershipMany([first.Id,second.Id],work.Id,true);
                managed.SetCollectionMembership(first.Id,study.Id,true);managed.TogglePin(first.Id);
                var managedOrder=managed.Entries.Select(x=>x.Id).ToArray();var created=first.CreatedUtc;
                int notifications=0;bool notificationsOutsideLock=true;
                managed.Changed+=()=>{
                    notifications++;
                    var read=Task.Run(()=>new{Definitions=managed.Collections,Entries=managed.Entries});
                    notificationsOutsideLock&=read.Wait(TimeSpan.FromSeconds(2));
                };
                Check(managed.RenameCollection(work.Id,"  Office  ")&&managed.Collections.Single(x=>x.Id==work.Id).Name=="Office","rename trims name and preserves collection ID");
                Check(notifications==1&&first.CollectionIds.Contains(work.Id)&&second.CollectionIds.Contains(work.Id),"rename preserves all memberships and notifies once");
                Check(work.Name=="Work","previous collection snapshot remains immutable after rename");
                Check(!managed.RenameCollection(work.Id,"STUDY")&&notifications==1&&managed.Collections.Single(x=>x.Id==work.Id).Name=="Office","duplicate rename rejected case-insensitively without changes");
                Check(managed.RenameCollection(work.Id,"Office")&&notifications==1,"unchanged rename succeeds without notification");
                Check(managed.RenameCollection(work.Id,"office")&&notifications==2&&managed.Collections.Single(x=>x.Id==work.Id).Name=="office","case-only rename updates displayed name");
                Check(!managed.RenameCollection(Guid.NewGuid(),"Absent")&&notifications==2,"rename of absent collection is a no-op");
                Throws<ArgumentException>(()=>managed.RenameCollection(work.Id," "),"empty rename rejected");
                Throws<ArgumentException>(()=>managed.RenameCollection(work.Id,new string('x',65)),"oversized rename rejected");
                Throws<ArgumentNullException>(()=>managed.RenameCollection(work.Id,null!),"null rename rejected");
                Check(managed.DeleteCollection(work.Id)&&notifications==3&&managed.Collections.Single().Id==study.Id,"collection deletion removes only intended definition and notifies once");
                Check(first.CollectionIds.SequenceEqual([study.Id])&&second.CollectionIds.Count==0,"collection deletion detaches all affected entries and preserves other memberships");
                Check(managed.Entries.Select(x=>x.Id).SequenceEqual(managedOrder)&&managed.Entries[1]==first&&first.IsPinned&&first.CreatedUtc==created&&first.Text=="first ordinary collection management note","collection deletion preserves entries, payload, pin, time and chronology");
                Check(!managed.DeleteCollection(work.Id)&&notifications==3,"repeated deletion of absent collection is a no-op");
                Check(notificationsOutsideLock,"rename and delete callbacks run outside mutation lock");
                managed.Dispose();
                int afterDispose=notifications;
                Check(!managed.RenameCollection(study.Id,"After exit")&&!managed.DeleteCollection(study.Id)&&notifications==afterDispose,"disposed collection mutations are no-ops");
            }
            using(var web=new MemoryHistoryStore()){
                Check(web.Add(Text("www.google.com"))&&web.Entries[0].Kind=="Url","www link classified offline without changing copied text");
                Check(web.Entries[0].Text=="www.google.com","www classification preserves original bytes/text");
                Check(web.Add(Text("www.google.com/search?q=lethen"))&&web.Entries[0].Kind=="Url","www path and query are links");
                Check(web.Add(Text("look at www.google.com please"))&&web.Entries[0].Kind=="Text","prose with embedded link stays text");
                Check(web.Add(Text("www.example.com@other.invalid"))&&web.Entries[0].Kind=="Text","ambiguous credentials are not a www shortcut");
            }
            using(var edits=new MemoryHistoryStore()){
                edits.Add(Text("original ordinary editable sentence"));var original=edits.Entries[0];
                var editCollection=edits.CreateCollection("Editing");
                edits.TogglePin(original.Id);edits.ToggleFavorite(original.Id);edits.SetCollectionMembership(original.Id,editCollection.Id,true);
                edits.Add(Text("another ordinary editable sentence"));var other=edits.Entries[0];
                var editOrder=edits.Entries.Select(x=>x.Id).ToArray();int notifications=0;edits.Changed+=()=>notifications++;
                Check(edits.EditText(original,"updated ordinary editable sentence")==TextEditResult.Success,"plain text edit accepted");
                var updated=edits.Entries.Single(x=>x.Id==original.Id);
                Check(updated.Text=="updated ordinary editable sentence"&&updated.CreatedUtc==original.CreatedUtc&&updated.LastSeenUtc==original.LastSeenUtc&&edits.Entries.Select(x=>x.Id).SequenceEqual(editOrder),"edit preserves identity, timestamps and chronology");
                Check(updated.IsPinned&&updated.IsFavorite&&updated.CollectionIds.Single()==editCollection.Id&&notifications==1,"edit preserves metadata and notifies once");
                Check(Encoding.Unicode.GetString(updated.Formats["UnicodeText"])==updated.Text+"\0","saved UnicodeText agrees with preview/search text");
                Check(edits.EditText(original,"stale ordinary edit attempt")==TextEditResult.Conflict,"stale editor cannot overwrite newer entry");
                Check(edits.EditText(updated,other.Text)==TextEditResult.Duplicate&&notifications==1,"duplicate edit preserves original without notification");
                using(var blocked=new MemoryHistoryStore()){
                    blocked.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Skip});
                    blocked.Add(Text("ordinary unprotected edit fixture"));var unprotected=blocked.Entries.Single();
                    Check(blocked.EditText(unprotected,"ThisIsMyPass594o7")==TextEditResult.SensitiveBlocked,"password-like unprotected edit obeys default protection");
                    Check(blocked.EditText(unprotected,"-----BEGIN PRIVATE KEY----- synthetic test fixture")==TextEditResult.SensitiveBlocked,"unprotected secret edit obeys capture protection");
                }
                Check(edits.EditText(updated,"a\0b")==TextEditResult.InvalidText&&edits.EditText(updated,"\ud800")==TextEditResult.InvalidText,"null and malformed Unicode rejected atomically");
                Check(edits.EditText(updated,new string('a',MemoryHistoryStore.MaximumItemBytes/2))==TextEditResult.InvalidText,"oversized edit rejected before allocation");
                Check(edits.EditText(updated,updated.Text)==TextEditResult.Success&&notifications==1,"unchanged plain text edit does not notify");
                Check(edits.EditText(updated,"https://example.test/edited")==TextEditResult.Success&&edits.Entries.Single(x=>x.Id==updated.Id).Kind=="Url","edited URL reclassified without moving entry");
                edits.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=30});
                edits.Add(Text("-----BEGIN PRIVATE KEY----- synthetic expiry fixture"));var editSensitive=edits.Entries[0];
                Check(edits.EditText(editSensitive,"harmless edited sentence")==TextEditResult.Success,"opted-in editSensitive entry can be edited");
                var sensitiveEdit=edits.Entries.Single(x=>x.Id==editSensitive.Id);
                Check(sensitiveEdit.IsSensitive&&sensitiveEdit.ExpiresAtUtc<=editSensitive.ExpiresAtUtc,"editing never extends editSensitive expiry or removes sensitivity");
                edits.PurgeExpired(editSensitive.ExpiresAtUtc!.Value.AddSeconds(1));
                Check(edits.EditText(sensitiveEdit,"late ordinary edit")==TextEditResult.NotFound,"expired entry cannot be revived by editor");
            }
            using(var rich=new MemoryHistoryStore()){
                rich.Add(new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("ordinary rich note\0")},{"Rich Text Format",Encoding.ASCII.GetBytes(@"{\rtf1\ansi ordinary rich note}")}}));
                var richEntry=rich.Entries.Single();
                Check(richEntry.Kind=="RichText"&&rich.EditText(richEntry,"edited rich note as plain text")==TextEditResult.Success,"rich text can be explicitly converted to plain text");
                var edited=rich.Entries.Single();
                Check(edited.Kind=="Text"&&edited.Formats.Count==1&&!edited.HasFormat("Rich Text Format"),"old rich payload removed after plain text edit");
            }
            using(var bulk=new MemoryHistoryStore()){
                bulk.Add(Text("first ordinary bulk test sentence"));var first=bulk.Entries[0];
                bulk.Add(Text("second ordinary bulk test sentence"));var second=bulk.Entries[0];
                bulk.Add(Text("third ordinary bulk test sentence"));var third=bulk.Entries[0];
                int notifications=0;bulk.Changed+=()=>notifications++;
                var created=first.CreatedUtc;var bulkOrder=bulk.Entries.Select(x=>x.Id).ToArray();
                bulk.SetPinned([first.Id,second.Id,first.Id,Guid.NewGuid()],true);
                Check(notifications==1&&first.IsPinned&&second.IsPinned&&!third.IsPinned,"bulk pin changes only selected entries with one notification");
                bulk.SetPinned([first.Id,second.Id],true);
                Check(notifications==1&&first.CreatedUtc==created&&bulk.Entries.Select(x=>x.Id).SequenceEqual(bulkOrder),"bulk pin is idempotent and preserves chronology");
                Check(bulk.RemoveMany([first.Id,second.Id,first.Id,Guid.NewGuid()])==0&&notifications==1,"bulk deletion cannot remove pinned entries");
                bulk.Remove(first.Id);Check(bulk.Entries.Count==3&&notifications==1,"direct deletion cannot remove a pinned entry");
                bulk.SetPinned([first.Id],false);
                Check(bulk.RemoveMany([first.Id,second.Id,third.Id])==2&&bulk.Entries.Single().Id==second.Id,"mixed deletion removes only unpinned entries after explicit unpinning");
            }
            using var store=new MemoryHistoryStore();
            int changes=0;store.Changed+=()=>changes++;
            var collection=store.CreateCollection("  Work  ");
            Check(collection.Name=="Work"&&store.Collections.Count==1,"trimmed collection created");
            int before=changes;
            Check(store.CreateCollection("work").Id==collection.Id&&changes==before,"duplicate name returns existing without notification");
            Throws<ArgumentException>(()=>store.CreateCollection(" "),"empty name rejected");
            Throws<ArgumentException>(()=>store.CreateCollection(new string('x',65)),"oversized name rejected");
            var definitions=store.Collections;
            if(definitions is HistoryCollection[] definitionArray)definitionArray[0]=new(Guid.NewGuid(),"changed copy");
            Check(store.Collections[0].Id==collection.Id,"collection definitions snapshot cannot mutate store");

            var snapshot=Text("first ordinary copied sentence");
            Check(store.Add(snapshot),"entry admitted");
            var entry=store.Entries[0];
            Check(!entry.IsFavorite&&!entry.IsPinned&&entry.CollectionIds.Count==0,"independent states default off");
            store.ToggleFavorite(entry.Id);
            Check(entry.IsFavorite&&!entry.IsPinned&&entry.CollectionIds.Count==0,"favorite independent from pin and collections");
            store.SetCollectionMembership(entry.Id,collection.Id,true);
            Check(entry.CollectionIds.SequenceEqual(new[]{collection.Id}),"collection membership attached");
            before=changes;store.SetCollectionMembership(entry.Id,collection.Id,true);
            Check(changes==before&&entry.CollectionIds.Count==1,"repeated attach is idempotent");
            var memberships=entry.CollectionIds;
            if(memberships is Guid[] membershipArray)membershipArray[0]=Guid.NewGuid();
            Check(entry.CollectionIds.Single()==collection.Id,"membership getter returns defensive copy");
            store.TogglePin(entry.Id);var time=entry.LastSeenUtc;
            store.Add(Text("second ordinary copied sentence"));
            var order=store.Entries.Select(x=>x.Id).ToArray();before=changes;store.Add(snapshot);
            Check(entry.IsFavorite&&entry.IsPinned&&entry.CollectionIds.Single()==collection.Id,"duplicate preserves all independent states");
            Check(store.Entries.Select(x=>x.Id).SequenceEqual(order.Reverse())&&entry.LastSeenUtc>time&&changes==before+1,"repeat copy promotes once");
            store.SetCollectionMembership(entry.Id,collection.Id,false);
            Check(entry.CollectionIds.Count==0&&entry.IsFavorite&&entry.IsPinned,"membership detached without changing favorite or pin");
            before=changes;store.SetCollectionMembership(entry.Id,collection.Id,false);
            store.SetCollectionMembership(Guid.NewGuid(),collection.Id,true);
            store.SetCollectionMembership(entry.Id,Guid.NewGuid(),true);
            store.ToggleFavorite(Guid.NewGuid());
            Check(changes==before,"unknown IDs and repeated detach are no-op");
            store.Clear();
            Check(store.Entries.Count==1&&store.Collections.Count==1,"clear preserves pinned entries and collection definitions");
            store.ToggleFavorite(entry.Id);
            Check(!entry.IsFavorite&&entry.IsPinned,"favorite toggled independently");
            store.TogglePin(entry.Id);store.Remove(entry.Id);
            Check(store.Entries.Count==0&&store.Collections.Single().Id==collection.Id,"entry removal preserves collection definition");
            before=changes;store.Clear(true);Check(changes==before,"empty clear does not notify");

            store.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary,SensitiveHistorySeconds=5});
            Check(store.Add(Text("-----BEGIN PRIVATE KEY----- generated synthetic fixture")),"sensitive fixture admitted only after opt-in");
            var sensitive=store.Entries[0];store.ToggleFavorite(sensitive.Id);store.SetCollectionMembership(sensitive.Id,collection.Id,true);store.TogglePin(sensitive.Id);
            var sensitiveDeadline=sensitive.ExpiresAtUtc;
            store.PurgeExpired(sensitive.ExpiresAtUtc!.Value.AddSeconds(1));
            Check(store.Entries.Single().Id==sensitive.Id&&store.Collections.Count==1&&sensitive.ExpiresAtUtc==sensitiveDeadline,"pin suspends sensitive expiry without extending its original deadline");
            Check(store.ExportArchive(new HashSet<Guid>{sensitive.Id},true,-1).Entries.Single().IsSensitive,"explicit sensitive bookmark authorizes durable storage");
            store.TogglePin(sensitive.Id);store.SetCollectionMembership(sensitive.Id,collection.Id,false);store.PurgeExpired(sensitiveDeadline!.Value.AddSeconds(1));
            Check(store.Entries.Count==0&&store.Collections.Count==1,"unpin restores the original sensitive deadline and purges an expired entry, keeping its collection");

            bool outsideLock=false;
            store.Changed+=()=>
            {
                var read=Task.Run(()=>store.Collections.Count);
                outsideLock=read.Wait(TimeSpan.FromSeconds(2));
            };
            store.CreateCollection("Other");Check(outsideLock,"changed notification is outside mutation lock");
            store.Dispose();
            Check(store.Entries.Count==0&&store.Collections.Count==0,"dispose clears entries and collection definitions");
            Throws<ObjectDisposedException>(()=>store.CreateCollection("After exit"),"disposed store rejects new collection");
            Check(!store.Add(Text("ordinary after exit")),"disposed store still rejects history");
            using var fresh=new MemoryHistoryStore();
            Check(fresh.Collections.Count==0&&fresh.Entries.Count==0,"new session has no collections or favorites");
            Console.WriteLine($"Results: {_passed} passed; no disk or Clipboard operations.");return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
    }
}

