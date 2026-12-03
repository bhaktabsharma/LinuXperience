namespace LinuXperience.Shell;

/// <summary>Runs work on a dedicated STA thread (needed for shell/COM automation such as reading .lnk files).</summary>
public static class StaTask
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var source = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            try { source.SetResult(work()); }
            catch (Exception ex) { source.SetException(ex); }
        })
        { IsBackground = true, Name = "LinuXperience STA worker" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return source.Task;
    }
}
