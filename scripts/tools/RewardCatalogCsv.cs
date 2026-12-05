using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Godot;
using Kuros.Items;
using Kuros.Systems.Rewards;
using Kuros.Systems.Shop;

namespace Kuros.Tools;

/// <summary>奖励四表的离线维护入口。先解析/校验完整数据，再暂存并提交资源，失败恢复原文件。</summary>
[Tool]
public partial class RewardCatalogCsv : RefCounted
{
    [Export] public string CatalogPath { get; set; } = "res://resources/rewards/default_reward_catalog.tres";
    [Export] public string ShopPath { get; set; } = "res://resources/shop/DefaultShopCatalog.tres";
    public string LastError { get; private set; } = "";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] RewardColumns = {"ResourcePath","RewardId","RewardKind","DisplayName","IconPath","DescriptionTemplate","Service","ChoiceCount","ConsumableKind","Amount","MinimumAmount","MaximumAmount","PriceMultiplier","ItemPath","Quantity","CandidatePaths"};
    private static readonly string[] OfferColumns = {"ResourcePath","OfferId","PoolId","PoolCount","AllowDuplicates","RewardId","RewardRarity","BasePrice","Stock","SelectionWeight","IconOverride","NameOverride","DescriptionOverride"};
    private static readonly string[] EntryColumns = {"PoolId","EntryId","RewardId","RewardRarity","WeightWithinRarity","UnavailablePolicy","FallbackRewardId"};
    private static readonly string[] ProfileColumns = {"ResourcePath","ProfileId","PoolId","RarityMode","CommonChancePercent","RareChancePercent","RareBonusPerDifficultyTierPercent","RareBonusPerExtraObjectivePercent","MaximumRareChancePercent","CommonFallbackId","RareFallbackId","PresentationPath","PickupScenePath","CoinScenePath"};
    private sealed record Row(Dictionary<string,string> Values)
    {
        public string this[string key] => Values.TryGetValue(key,out var value) ? value : throw new FormatException("Missing column: "+key);
    }
    private static string F(object? value) => value is IFormattable number ? number.ToString(null,Invariant) : value?.ToString() ?? "";
    private static string Percent(float value) => Math.Round(value*100d,4).ToString("0.####",Invariant);
    private static int Int(string text) => int.Parse(text,NumberStyles.Integer,Invariant);
    private static float Number(string text)
    { float value=float.Parse(text,NumberStyles.Float,Invariant); if(!float.IsFinite(value))throw new FormatException("Number must be finite");return value; }
    private static T EnumValue<T>(string text) where T:struct,Enum => Enum.GetNames<T>().Contains(text,StringComparer.Ordinal)
        ? Enum.Parse<T>(text) : throw new FormatException($"Invalid {typeof(T).Name}: {text}");
    private static string Ref(Resource? resource) => resource == null ? "" : string.IsNullOrEmpty(resource.ResourcePath) || resource.ResourcePath.Contains("::") ? "@embedded" : resource.ResourcePath;
    private static T? Load<T>(string path) where T:Resource => string.IsNullOrWhiteSpace(path) ? null
        : ResourceLoader.Load<T>(path) ?? throw new FormatException("Cannot load resource: "+path);
    private static string Absolute(string path)
    {
        if(!path.StartsWith("res://",StringComparison.Ordinal))throw new FormatException("Only res:// paths are supported");
        string full=Path.GetFullPath(ProjectSettings.GlobalizePath(path));
        string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(ProjectSettings.GlobalizePath("res://")))+Path.DirectorySeparatorChar;
        if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new FormatException("Path escapes the project");
        return full;
    }
    private static string DirectoryOf(string path) => path[..(path.LastIndexOf('/')+1)];
    private static string Canonical(string path) => ProjectSettings.LocalizePath(Absolute(path)).Replace('\\','/');
    private static void Owned(string path,string root)
    {
        if(!path.EndsWith(".tres",StringComparison.OrdinalIgnoreCase)
            || !Absolute(path).StartsWith(Absolute(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Resource path is outside its catalog directory: "+path);
    }
    private static string Kind(RewardDefinition reward) => reward.GetType().Name.Replace("RewardDefinition","");
    private static RewardDefinition NewReward(string kind) => kind switch
    {
        "BuildService"=>new BuildServiceRewardDefinition(),"BuildConsumable"=>new BuildConsumableRewardDefinition(),
        "Experience"=>new ExperienceRewardDefinition(),"Health"=>new HealthRewardDefinition(),"Currency"=>new CurrencyRewardDefinition(),
        "ShopCoupon"=>new ShopCouponRewardDefinition(),"Item"=>new ItemRewardDefinition(),"RandomItem"=>new RandomItemRewardDefinition(),
        _=>throw new FormatException("Unknown RewardKind: "+kind)
    };
    private static Dictionary<string,string> Parameters(RewardDefinition reward)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var column in RewardColumns.Skip(6))
        {
            string property=column switch {"ConsumableKind"=>"Kind","ItemPath"=>"Item","CandidatePaths"=>"Candidates",_=>column};
            var info=reward.GetType().GetProperty(property);
            if(info==null)continue;
            object? value=info.GetValue(reward);
            result[column]=value switch
            {
                Resource resource=>Ref(resource),Godot.Collections.Array<ItemDefinition> items=>string.Join("|",items.Select(Ref)),_=>F(value)
            };
        }
        return result;
    }
    private static void ApplyParameters(RewardDefinition reward,Row row)
    {
        foreach(var column in Parameters(reward).Keys)
        {
            string text=row[column]; if(text.Length==0||text=="@embedded")continue;
            string property=column switch {"ConsumableKind"=>"Kind","ItemPath"=>"Item","CandidatePaths"=>"Candidates",_=>column};
            var info=reward.GetType().GetProperty(property)!; Type type=info.PropertyType;
            object? value;
            if(type.IsEnum)
            { if(!Enum.GetNames(type).Contains(text,StringComparer.Ordinal))throw new FormatException("Invalid enum: "+text);value=Enum.Parse(type,text); }
            else if(type==typeof(int))value=Int(text);
            else if(type==typeof(float))value=Number(text);
            else if(type==typeof(ItemDefinition))value=Load<ItemDefinition>(text);
            else if(type==typeof(Godot.Collections.Array<ItemDefinition>))
                value=new Godot.Collections.Array<ItemDefinition>(text.Split('|',StringSplitOptions.RemoveEmptyEntries).Select(path=>Load<ItemDefinition>(path)!));
            else throw new FormatException("Unsupported reward parameter: "+property);
            info.SetValue(reward,value);
        }
    }
    private IEnumerable<ChestRewardProfile> Profiles() => Directory.EnumerateFiles(Absolute(DirectoryOf(CatalogPath)),"*.tres")
        .Where(path=>Path.GetFullPath(path)!=Absolute(CatalogPath))
        .Select(path=>ResourceLoader.Load<Resource>(ProjectSettings.LocalizePath(path))).OfType<ChestRewardProfile>();
    public bool ExportData(string directory="res://data",string suffix="")
    {
        try
        {
            LastError="";
            var catalog=Load<RewardCatalog>(CatalogPath)!;
            if(!catalog.Validate(out var error))throw new FormatException(error);
            var rewards=new List<string[]>();
            foreach(var reward in catalog.Rewards)
            {
                var parameters=Parameters(reward);
                rewards.Add(new[]{Ref(reward),reward.RewardId,Kind(reward),reward.DisplayName,Ref(reward.Icon),reward.DescriptionTemplate}
                    .Concat(RewardColumns.Skip(6).Select(column=>parameters.GetValueOrDefault(column,""))).ToArray());
            }
            var shop=Load<ShopCatalog>(ShopPath)!;var offers=new List<string[]>();
            foreach(var pool in shop.Pools)
            {
                if(string.IsNullOrWhiteSpace(pool.PoolId))throw new FormatException("Shop pool requires PoolId");
                foreach(var offer in pool.Offers)offers.Add(new[]{Ref(offer),offer.OfferId,pool.PoolId,F(pool.Count),F(pool.AllowDuplicates),offer.Product!.RewardId,
                    offer.Rarity.ToString(),F(offer.BasePrice),F(offer.Stock),F(offer.SelectionWeight),Ref(offer.IconOverride),offer.NameOverride,offer.DescriptionOverride});
            }
            var profiles=Profiles().ToArray();var profileRows=new List<string[]>();var entries=new List<string[]>();
            var poolRows=new Dictionary<string,string>();
            foreach(var profile in profiles)
            {
                if(!profile.Validate(out error))throw new FormatException(error);
                profileRows.Add(new[]{Ref(profile),profile.ProfileId,profile.PoolId,profile.RarityMode.ToString(),Percent(1-profile.BaseRareChance),Percent(profile.BaseRareChance),
                    Percent(profile.RareBonusPerDifficultyTier),Percent(profile.RareBonusPerExtraObjective),Percent(profile.MaximumRareChance),profile.CommonFallback?.RewardId??"",profile.RareFallback?.RewardId??"",
                    Ref(profile.Presentation),Ref(profile.PickupScene),Ref(profile.CoinScene)});
                var rows=profile.Entries.Select(entry=>new[]{profile.PoolId,entry.EntryId,entry.Reward!.RewardId,entry.Rarity.ToString(),F(entry.WeightWithinRarity),entry.UnavailablePolicy.ToString(),entry.Fallback?.RewardId??""}).ToArray();
                string fingerprint=string.Join("\n",rows.Select(row=>string.Join("\t",row)));
                if(poolRows.TryGetValue(profile.PoolId,out var prior))
                { if(prior!=fingerprint)throw new FormatException("Conflicting chest pool: "+profile.PoolId); }
                else {poolRows.Add(profile.PoolId,fingerprint);entries.AddRange(rows);}
            }
            Write(directory,"rewards.csv"+suffix,RewardColumns,rewards);Write(directory,"shop_offers.csv"+suffix,OfferColumns,offers);
            Write(directory,"chest_rewards.csv"+suffix,EntryColumns,entries);Write(directory,"chest_profiles.csv"+suffix,ProfileColumns,profileRows);
            GD.Print($"[RewardCatalogCsv] Exported {rewards.Count} rewards, {offers.Count} offers, {entries.Count} chest entries, {profiles.Length} profiles");return true;
        }
        catch(Exception error){LastError=error.Message;GD.PushWarning("[RewardCatalogCsv] "+LastError);return false;}
    }
    public bool ImportData(string directory="res://data",bool validateOnly=false)
    {
        try
        {
            LastError="";
            var writes=new Dictionary<string,Resource>(StringComparer.OrdinalIgnoreCase);
            var rewards=new Dictionary<string,RewardDefinition>(StringComparer.Ordinal);
            var catalog=(RewardCatalog)Load<RewardCatalog>(CatalogPath)!.Duplicate(); catalog.Rewards=new();
            foreach(var row in Read(directory,"rewards.csv",RewardColumns))
            {
                string path=Canonical(row["ResourcePath"]);Owned(path,DirectoryOf(CatalogPath).TrimEnd('/'));
                if(path==CatalogPath)throw new FormatException("Reward cannot overwrite its catalog");
                var old=ResourceLoader.Exists(path)?Load<RewardDefinition>(path):null;
                var reward=old!=null && Kind(old)==row["RewardKind"] ? (RewardDefinition)old.Duplicate() : NewReward(row["RewardKind"]);
                reward.RewardId=row["RewardId"];reward.DisplayName=row["DisplayName"];reward.DescriptionTemplate=row["DescriptionTemplate"];
                if(row["IconPath"]!="@embedded")reward.Icon=Load<Texture2D>(row["IconPath"]);
                ApplyParameters(reward,row);
                if(reward is BuildServiceRewardDefinition build)build.Fallback=null;
                if(!reward.IsValid || string.IsNullOrWhiteSpace(reward.RewardId) || !rewards.TryAdd(reward.RewardId,reward))throw new FormatException("Invalid or duplicate RewardId: "+reward.RewardId);
                _=reward.GetDescription();catalog.Rewards.Add(reward);writes.Add(path,reward);
            }
            if(!catalog.Validate(out string reason))throw new FormatException(reason);
            RewardDefinition? Find(string id)=>id.Length==0?null:rewards.GetValueOrDefault(id)??throw new FormatException("Unknown RewardId: "+id);
            var shop=(ShopCatalog)Load<ShopCatalog>(ShopPath)!.Duplicate();shop.Rewards=catalog;shop.Pools=new();
            var pools=new Dictionary<string,ShopOfferPool>();var offerIds=new HashSet<string>();
            foreach(var row in Read(directory,"shop_offers.csv",OfferColumns))
            {
                string path=Canonical(row["ResourcePath"]);Owned(path,DirectoryOf(ShopPath).TrimEnd('/'));
                if(path==ShopPath)throw new FormatException("Offer cannot overwrite its catalog");
                string poolId=row["PoolId"]; int count=Int(row["PoolCount"]); bool duplicates=bool.Parse(row["AllowDuplicates"]);
                if(string.IsNullOrWhiteSpace(poolId)||count<0||count>20)throw new FormatException("Invalid shop pool");
                if(!pools.TryGetValue(poolId,out var pool))
                {pools.Add(poolId,pool=new ShopOfferPool{PoolId=poolId,Count=count,AllowDuplicates=duplicates});shop.Pools.Add(pool);}
                if(pool.Count!=count||pool.AllowDuplicates!=duplicates)throw new FormatException("Conflicting shop pool settings: "+poolId);
                var offer=ResourceLoader.Exists(path)?(ShopOfferDefinition)Load<ShopOfferDefinition>(path)!.Duplicate():new ShopOfferDefinition();
                offer.OfferId=row["OfferId"];offer.Product=Find(row["RewardId"]);offer.Rarity=EnumValue<ShopRarity>(row["RewardRarity"]);
                offer.BasePrice=Int(row["BasePrice"]);offer.Stock=Int(row["Stock"]);offer.SelectionWeight=Number(row["SelectionWeight"]);
                if(row["IconOverride"]!="@embedded")offer.IconOverride=Load<Texture2D>(row["IconOverride"]);
                offer.NameOverride=row["NameOverride"];offer.DescriptionOverride=row["DescriptionOverride"];
                if(!offer.IsValid||offer.SelectionWeight<0||!offerIds.Add(offer.OfferId))throw new FormatException("Invalid or duplicate OfferId");
                pool.Offers.Add(offer);writes.Add(path,offer);
            }
            if(shop.Pools.Count==0)throw new FormatException("Shop must contain at least one pool");
            var chestPools=new Dictionary<string,Godot.Collections.Array<ChestRewardEntry>>();var entryIds=new HashSet<string>();
            foreach(var row in Read(directory,"chest_rewards.csv",EntryColumns))
            {
                string poolId=row["PoolId"];if(string.IsNullOrWhiteSpace(poolId))throw new FormatException("Empty chest PoolId");
                var entry=new ChestRewardEntry{EntryId=row["EntryId"],Reward=Find(row["RewardId"]),Rarity=EnumValue<RewardRarity>(row["RewardRarity"]),
                    WeightWithinRarity=Number(row["WeightWithinRarity"]),UnavailablePolicy=EnumValue<UnavailableRewardPolicy>(row["UnavailablePolicy"]),Fallback=Find(row["FallbackRewardId"])};
                if(!entry.IsValid||!entryIds.Add(poolId+"/"+entry.EntryId))throw new FormatException("Invalid or duplicate chest EntryId");
                if(!chestPools.TryGetValue(poolId,out var pool))chestPools.Add(poolId,pool=new());pool.Add(entry);
            }
            var profileIds=new HashSet<string>();var usedPools=new HashSet<string>();
            foreach(var row in Read(directory,"chest_profiles.csv",ProfileColumns))
            {
                string path=Canonical(row["ResourcePath"]);Owned(path,DirectoryOf(CatalogPath).TrimEnd('/'));
                var profile=ResourceLoader.Exists(path)?(ChestRewardProfile)Load<ChestRewardProfile>(path)!.Duplicate():new ChestRewardProfile();
                profile.ProfileId=row["ProfileId"];profile.PoolId=row["PoolId"];profile.Catalog=catalog;
                if(!chestPools.TryGetValue(profile.PoolId,out var pool))throw new FormatException("Unknown chest PoolId: "+profile.PoolId);
                usedPools.Add(profile.PoolId);profile.Entries=pool;profile.RarityMode=EnumValue<RewardRarityMode>(row["RarityMode"]);
                float common=Number(row["CommonChancePercent"]),rare=Number(row["RareChancePercent"]);
                if(common<0||rare<0||Math.Abs(common+rare-100)>.0001)throw new FormatException("Common and rare percentages must sum to 100");
                profile.BaseRareChance=rare/100;profile.RareBonusPerDifficultyTier=Number(row["RareBonusPerDifficultyTierPercent"])/100;
                profile.RareBonusPerExtraObjective=Number(row["RareBonusPerExtraObjectivePercent"])/100;profile.MaximumRareChance=Number(row["MaximumRareChancePercent"])/100;
                profile.CommonFallback=Find(row["CommonFallbackId"]);profile.RareFallback=Find(row["RareFallbackId"]);
                if(row["PresentationPath"]!="@embedded")profile.Presentation=Load<Kuros.Systems.Loot.LootDropPresentation>(row["PresentationPath"]);
                if(row["PickupScenePath"]!="@embedded")profile.PickupScene=Load<PackedScene>(row["PickupScenePath"]);
                if(row["CoinScenePath"]!="@embedded")profile.CoinScene=Load<PackedScene>(row["CoinScenePath"]);
                if(!profile.Validate(out reason)||!profileIds.Add(profile.ProfileId))throw new FormatException("Invalid/duplicate chest profile: "+reason);
                writes.Add(path,profile);
            }
            if(usedPools.Count!=chestPools.Count)throw new FormatException("Chest pool has no profile");
            writes.Add(CatalogPath,catalog);writes.Add(ShopPath,shop);
            if(!validateOnly)Commit(writes);
            GD.Print($"[RewardCatalogCsv] {(validateOnly?"Validated":"Imported")} {rewards.Count} rewards and all references");return true;
        }
        catch(Exception error){LastError=error.Message;GD.PushWarning("[RewardCatalogCsv] "+LastError);return false;}
    }
    private static void Commit(Dictionary<string,Resource> writes)
    {
        string staging=Absolute("res://.godot/reward-csv/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(staging);
        var backups=new Dictionary<string,byte[]?>();var originals=new Dictionary<string,Resource?>();var staged=new Dictionary<string,string>();
        try
        {
            foreach(var (path,resource) in writes)
            {
                string full=Absolute(path);backups[path]=File.Exists(full)?File.ReadAllBytes(full):null;
                originals[path]=ResourceLoader.Exists(path)?ResourceLoader.Load<Resource>(path):null;
                resource.TakeOverPath(path);
            }
            foreach(var (path,resource) in writes)
            {
                string temporary=Path.Combine(staging,staged.Count+".tres");
                long uid=ResourceLoader.GetResourceUid(path);
                if(ResourceSaver.Save(resource,ProjectSettings.LocalizePath(temporary))!=Error.Ok)throw new IOException("Cannot stage resource: "+path);
                if(uid!=-1 && ResourceSaver.SetUid(ProjectSettings.LocalizePath(temporary),uid)!=Error.Ok)throw new IOException("Cannot preserve UID: "+path);
                staged.Add(path,temporary);
            }
            foreach(var (path,temporary) in staged)
            {Directory.CreateDirectory(Path.GetDirectoryName(Absolute(path))!);File.Move(temporary,Absolute(path),true);}
        }
        catch
        {
            foreach(var (path,bytes) in backups)
                if(bytes!=null)File.WriteAllBytes(Absolute(path),bytes);else if(File.Exists(Absolute(path)))File.Delete(Absolute(path));
            foreach(var (path,resource) in originals)resource?.TakeOverPath(path);
            throw;
        }
        finally {Directory.Delete(staging,true);}
    }
    private static List<Row> Read(string directory,string file,string[] required)
    {
        var records=Parse(File.ReadAllText(Absolute(directory.TrimEnd('/')+"/"+file),new UTF8Encoding(false,true)).TrimStart('\ufeff'));
        if(records.Count==0)throw new FormatException("Empty CSV: "+file);
        var headers=records[0];headers[0]=headers[0].TrimStart('\ufeff');
        if(headers.Distinct(StringComparer.Ordinal).Count()!=headers.Length||required.Any(column=>!headers.Contains(column,StringComparer.Ordinal)))throw new FormatException("Missing or duplicate CSV header: "+file);
        return records.Skip(1).Where(record=>record.Any(value=>value.Length>0)).Select(record=>record.Length==headers.Length
            ?new Row(headers.Zip(record).ToDictionary(pair=>pair.First,pair=>pair.Second,StringComparer.Ordinal))
            :throw new FormatException("Column count mismatch: "+file)).ToList();
    }
    public static List<string[]> Parse(string text)
    {
        var records=new List<string[]>();var row=new List<string>();var cell=new StringBuilder();bool quoted=false,closed=false;
        for(int i=0;i<text.Length;i++)
        {
            char ch=text[i];
            if(quoted)
            {
                if(ch=='"') {if(i+1<text.Length&&text[i+1]=='"'){cell.Append('"');i++;}else{quoted=false;closed=true;}}
                else cell.Append(ch);
            }
            else if(ch==','||ch=='\n'||ch=='\r')
            {
                row.Add(cell.ToString());cell.Clear();closed=false;
                if(ch!=','){if(ch=='\r'&&i+1<text.Length&&text[i+1]=='\n')i++;records.Add(row.ToArray());row.Clear();}
            }
            else if(ch=='"'&&cell.Length==0&&!closed)quoted=true;
            else {if(closed||ch=='"')throw new FormatException("Malformed CSV quoting");cell.Append(ch);}
        }
        if(quoted)throw new FormatException("Unclosed CSV quote");
        if(cell.Length>0||row.Count>0||closed){row.Add(cell.ToString());records.Add(row.ToArray());}
        return records;
    }
    private static void Write(string directory,string file,string[] headers,IEnumerable<string[]> rows)
    {
        static string Escape(string value)=>value.IndexOfAny(new[]{',','"','\n','\r'})>=0?'"'+value.Replace("\"","\"\"")+'"':value;
        string path=Absolute(directory.TrimEnd('/')+"/"+file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,string.Join("\r\n",new[]{headers}.Concat(rows).Select(row=>string.Join(",",row.Select(Escape))))+"\r\n",new UTF8Encoding(true));
    }
}
