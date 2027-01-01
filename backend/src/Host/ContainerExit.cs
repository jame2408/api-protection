namespace ApiKeyManagement.Api;

/// <summary>
/// Ends the process after an unhandled exception when it is a container's first process. The runtime ends
/// itself with SIGABRT, which the kernel ignores for process 1: the container would stay up, using a whole
/// CPU and looking as if it were still starting.
/// </summary>
internal static class ContainerExit
{
    public static void OnUnhandledException()
    {
        // 其他環境維持原樣，傾印與偵錯不受影響。
        if (Environment.ProcessId == 1)
            AppDomain.CurrentDomain.UnhandledException += Exit;
    }

    private static void Exit(object sender, UnhandledExceptionEventArgs args)
    {
        // 結束得比執行階段自己印出例外還早，所以在這裡印。
        Console.Error.WriteLine($"Unhandled exception. {args.ExceptionObject}");
        Environment.Exit(1);
    }
}
