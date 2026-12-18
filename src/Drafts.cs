using System.Text.Json;
using System.IO;
namespace Local115;
record Draft(int mid, int rid, string digest, string code, string title, string file, string type, long size, bool ltx, bool uncertain = false);
class Drafts
{
    readonly Action<string> save;
    public List<Draft> Items { get; private set; }
    public Drafts(string json, Action<string> persist)
    {
        Items = JsonSerializer.Deserialize<List<Draft>>(json) ?? [];
        save = persist;
    }
    void Store(List<Draft> next) { save(JsonSerializer.Serialize(next)); Items = next; }
    public void Add(Draft d)
    {
        if (Items.Any(x => x.digest == d.digest)) throw new Exception("此资源已在暂存清单中");
        if (Items.Count >= 500) throw new Exception("暂存清单已满，请先提交或移除部分条目");
        Store([.. Items, d]);
    }
    public void Remove(string key) => Store(Items.Where(x => x.digest != key).ToList());
    public bool Reconcile(string key, CloudReply result)
    {
        if (!Items.Any(x => x.digest == key)) return false;
        if (result.ok) Remove(key);
        else if (result.unknown) Store(Items.Select(x => x.digest == key ? x with { uncertain = true } : x).ToList());
        else return false;
        return true;
    }
    public static Incoming? Check(Draft d)
    {
        if (d.uncertain) return null;
        try
        {
            var x = Wiki.Resolve(d.mid, d.rid);
            return CloudPlan.Digest(x.identity) == d.digest ? x : null;
        }
        catch { return null; }
    }
    public static void Test()
    {
        string saved = "[]";
        Drafts Load() => new(saved, x => saved = x);
        var d = Load();
        Draft Item(int i) => new(i, i, i.ToString(), "DEMO-" + i, "sample", "demo.mp4", "ED2K", 123, false);
        d.Add(Item(1)); d.Add(Item(2)); d.Add(Item(3));
        d = Load();
        try { d.Add(Item(2)); throw new InvalidOperationException(); } catch (Exception ex) when (ex.GetType() == typeof(Exception)) { }
        if (d.Items.Count != 3) throw new InvalidDataException();
        d.Reconcile("1", new(true, "", "")); d.Reconcile("2", new(false, "", "timeout", true)); d.Reconcile("3", new(false, "", "failed"));
        d = Load(); if (d.Items.Count != 2 || !d.Items[0].uncertain || d.Items[1].uncertain) throw new InvalidDataException();
        d.Remove("3"); if (Load().Items.Count != 1) throw new InvalidDataException();
    }
}
partial class MainWindow
{
    Drafts? draftStore;
    Drafts Queue => draftStore ??= new Drafts(verify ? "[]" : library.Get("cloud-drafts") ?? "[]", s => { if (!verify) library.Set("cloud-drafts", s); });
    Dictionary<(int, int), Draft> visibleDrafts = [];
    List<Draft>? queuePreview;
    bool submittingDrafts;
    void DraftStatus(string message = "") => Send("drafts", new { items = Queue.Items, message });
    void ChangeDraft(string op, string key, string arg)
    {
        try
        {
            if (op == "draftAdd")
            {
                if (!int.TryParse(key, out int mid) || !int.TryParse(arg, out int rid) || !visibleDrafts.TryGetValue((mid, rid), out var d))
                    throw new Exception("请重新打开作品详情");
                if (Drafts.Check(d) == null) throw new Exception("此资源已变更，请刷新 Wiki");
                Queue.Add(d); DraftStatus("已加入云下载暂存清单，尚未提交"); return;
            }
            if (op == "draftRemove")
            {
                if (submittingDrafts) throw new Exception("提交期间不能移除");
                Queue.Remove(key);
                if (queuePreview != null) { plan = null; queuePreview = null; }
            }
            DraftStatus();
        }
        catch (Exception ex) { DraftStatus(ex.GetType() == typeof(Exception) ? ex.Message : "暂存失败，请检查本地数据"); }
    }
    void Reconcile(string digest, CloudReply res)
    {
        try { if (Queue.Reconcile(digest, res)) DraftStatus(); }
        catch { Send("toast", "任务状态已变化，暂存清单未能保存，请先核对任务列表"); }
    }
}
