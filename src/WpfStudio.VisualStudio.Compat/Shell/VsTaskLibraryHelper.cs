using System.Windows.Threading;
using Microsoft.VisualStudio.Threading;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Starts work that nobody waits for, and logs what goes wrong in it.
/// </summary>
public static class VsTaskLibraryHelper
{
    public static Threading.JoinableTask StartOnIdle(this Threading.JoinableTaskFactory joinableTaskFactory, Action action, VsTaskRunContext priority = VsTaskRunContext.UIThreadBackgroundPriority)
    {
        return joinableTaskFactory.StartOnIdle(
            () =>
            {
                action();

                return System.Threading.Tasks.Task.CompletedTask;
            },
            priority);
    }

    public static Threading.JoinableTask StartOnIdle(this Threading.JoinableTaskFactory joinableTaskFactory, Func<System.Threading.Tasks.Task> asyncMethod, VsTaskRunContext priority = VsTaskRunContext.UIThreadBackgroundPriority)
    {
        var patient = joinableTaskFactory.WithPriority(priority);

        // A caller that holds the window's thread while it waits must not let this work in ahead of its turn.
        using (joinableTaskFactory.Context.SuppressRelevance())
        {
            return patient.RunAsync(async () =>
            {
                await patient.SwitchToMainThreadAsync(alwaysYield: true);
                await asyncMethod();
            });
        }
    }

    public static Threading.JoinableTask RunAsync(this Threading.JoinableTaskFactory joinableTaskFactory, VsTaskRunContext priority, Func<System.Threading.Tasks.Task> asyncMethod)
    {
        return joinableTaskFactory.WithPriority(priority).RunAsync(asyncMethod);
    }

    public static Threading.JoinableTask<T> RunAsync<T>(this Threading.JoinableTaskFactory joinableTaskFactory, VsTaskRunContext priority, Func<System.Threading.Tasks.Task<T>> asyncMethod)
    {
        return joinableTaskFactory.WithPriority(priority).RunAsync(asyncMethod);
    }

    public static void FileAndForget(this Threading.JoinableTask joinableTask, string faultEventName, string faultDescription = null, Func<Exception, bool> fileOnlyIf = null)
    {
        FileAndForget(joinableTask.Task, faultEventName, faultDescription, fileOnlyIf);
    }

    public static void FileAndForget(this System.Threading.Tasks.Task task, string faultEventName, string faultDescription = null, Func<Exception, bool> fileOnlyIf = null)
    {
        task.ContinueWith(
            done => Log(done.Exception?.InnerException, faultEventName, faultDescription, fileOnlyIf),
            System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted,
            System.Threading.Tasks.TaskScheduler.Default);
    }

    private static Threading.JoinableTaskFactory WithPriority(this Threading.JoinableTaskFactory joinableTaskFactory, VsTaskRunContext priority)
    {
        var dispatcher = Dispatcher.FromThread(joinableTaskFactory.Context.MainThread);

        return dispatcher is null ? joinableTaskFactory : joinableTaskFactory.WithPriority(dispatcher, PriorityOf(priority));
    }

    private static DispatcherPriority PriorityOf(VsTaskRunContext context) => context switch
    {
        VsTaskRunContext.UIThreadSend           => DispatcherPriority.Send,
        VsTaskRunContext.UIThreadNormalPriority => DispatcherPriority.Normal,
        VsTaskRunContext.UIThreadIdlePriority   => DispatcherPriority.ApplicationIdle,
        _                                       => DispatcherPriority.Background
    };

    private static void Log(Exception exception, string name, string description, Func<Exception, bool> fileOnlyIf)
    {
        if (exception is not null && (fileOnlyIf is null || fileOnlyIf(exception)))
        {
            ActivityLog.LogError(name, (description is null ? string.Empty : description + " ") + exception);
        }
    }
}
