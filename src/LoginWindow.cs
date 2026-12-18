using System.IO;
namespace Local115;
partial class MainWindow
{
    string? loginId;
    async Task Login115(string key, string device)
    {
        void Status(string status, string content) => Send("loginStatus", new { key, device, status, content });
        if (task != null || watching || reading) { Status("error", "当前正在处理其他任务，请稍后重试"); return; }
        loginId = key;
        task = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        try
        {
            await Drive.Login(library, device, Status, task.Token);
            Status("done", "已登录 115，可以同步片库");
            Snapshot();
        }
        catch (OperationCanceledException) { Status("error", task.IsCancellationRequested ? "已取消扫码" : "网络超时，请刷新二维码"); }
        catch (Exception ex) { Status("error", ex.GetType() == typeof(Exception) ? ex.Message : "授权未完成，请检查网络后重试"); }
        finally { loginId = null; task.Dispose(); task = null; }
    }
}
