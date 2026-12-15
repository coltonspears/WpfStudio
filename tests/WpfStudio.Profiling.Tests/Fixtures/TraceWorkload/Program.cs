using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace WpfStudio.TraceWorkload;

/// <summary>CPU work with a known shape: Checkout calls PriceOrder (about two thirds) and RenderReceipt (about one third), and both reach Hash.</summary>
public static class Orders
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Checkout(int milliseconds)
    {
        long sum = PriceOrder(milliseconds * 2 / 3);
        return sum + RenderReceipt(milliseconds / 3);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long PriceOrder(int milliseconds) => Hash(milliseconds);
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long RenderReceipt(int milliseconds) => Hash(milliseconds);
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Hash(int milliseconds)
    {
        long value = 17;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
            for (int i = 0; i < 20_000; i++) value = unchecked(value * 31 + i);
        return value;
    }
    /// <summary>Recursion the analysis must not double count: the inclusive time of Descend is the time of the outermost call.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Descend(int depth, int milliseconds) => depth == 0 ? Hash(milliseconds) : Descend(depth - 1, milliseconds) + 1;
}

public static class Inventory
{
    private static readonly object Gate = new object();
    /// <summary>One thread holds the lock while the other waits for it, so the runtime reports contention with a duration.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Contend(int milliseconds)
    {
        using var held = new ManualResetEventSlim();
        var holder = new Thread(() => { lock (Gate) { held.Set(); Thread.Sleep(milliseconds); } }) { Name = "inventory-holder", IsBackground = true };
        holder.Start();
        held.Wait();
        WaitForStock();
        holder.Join();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void WaitForStock() { lock (Gate) { GC.KeepAlive(Gate); } }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Nap(int milliseconds) => Thread.Sleep(milliseconds);
}

public static class Failures
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ThrowAndCatch(int count)
    {
        int caught = 0;
        for (int i = 0; i < count; i++)
        {
            try { Validate(i); }
            catch (InvalidOperationException) { caught++; }
        }
        return caught;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Validate(int line) => throw new InvalidOperationException("Order line " + line + " has no price.");
}

public static class Catalog
{
    public static readonly List<byte[]> Kept = new List<byte[]>();
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long LoadImages(int megabytes)
    {
        long total = 0;
        for (int i = 0; i < megabytes * 16; i++)
        {
            var image = new byte[64 * 1024];
            image[0] = (byte)i;
            total += image.Length;
            if (i % 64 == 0) Kept.Add(image);
        }
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        return total;
    }
}

[EventSource(Name = "WpfStudio-TraceWorkload")]
public sealed class WorkloadEvents : EventSource
{
    public static readonly WorkloadEvents Log = new WorkloadEvents();
    [Event(1, Level = EventLevel.Informational)] public void ImportStart(string file) => WriteEvent(1, file);
    [Event(2, Level = EventLevel.Informational)] public void ImportStop(int rows) => WriteEvent(2, rows);
    [Event(3, Level = EventLevel.Informational)] public void Milestone(string name, int value) => WriteEvent(3, name, value);
}

public static class Spans
{
    public static readonly ActivitySource Source = new ActivitySource("WpfStudio.TraceWorkload");
    /// <summary>A parent span with two children of known lengths, so span durations and nesting can be asserted.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void PlaceOrder(int milliseconds)
    {
        using var order = Source.StartActivity("PlaceOrder");
        order?.SetTag("order.id", 4711);
        using (var query = Source.StartActivity("LoadCustomer")) { query?.SetTag("db.table", "Customers"); Thread.Sleep(milliseconds); }
        using (var query = Source.StartActivity("SaveOrder")) { query?.SetTag("db.table", "Orders"); Thread.Sleep(milliseconds * 2); }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Import(int milliseconds)
    {
        WorkloadEvents.Log.ImportStart("orders.csv");
        Thread.Sleep(milliseconds);
        WorkloadEvents.Log.ImportStop(128);
        WorkloadEvents.Log.Milestone("imported", 128);
    }
}

public static class Waits
{
    /// <summary>Blocks a thread on a task, the pattern that starves thread pools and freezes UI threads.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void BlockOnTask(int milliseconds) => Task.Delay(milliseconds).Wait();
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<long> AwaitWork(int milliseconds)
    {
        await Task.Delay(10).ConfigureAwait(false);
        return Orders.Hash(milliseconds);
    }
}

/// <summary>
/// A synchronization context that asks to be told of waits, as a WPF dispatcher's does. The runtime then calls the
/// context to do the waiting, whatever the wait is for, so the context's frames sit between a wait and the code that
/// waits. A recording has to see through them to say what a UI thread is blocked on.
/// </summary>
public sealed class RelaySynchronizationContext : SynchronizationContext
{
    private static readonly object Door = new object();

    public RelaySynchronizationContext() => SetWaitNotificationRequired();

    public override int Wait(IntPtr[] waitHandles, bool waitAll, int millisecondsTimeout) => WaitHelper(waitHandles, waitAll, millisecondsTimeout);

    /// <summary>A thread with such a context blocks on a task, then waits for a lock.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Run(int milliseconds)
    {
        var thread = new Thread(() =>
        {
            SetSynchronizationContext(new RelaySynchronizationContext());
            AwaitBlocking(milliseconds);
            Enter(milliseconds);
        }) { Name = "relay-context", IsBackground = true };
        thread.Start();
        thread.Join();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AwaitBlocking(int milliseconds) => Task.Delay(milliseconds).Wait();
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Enter(int milliseconds)
    {
        using var held = new ManualResetEventSlim();
        var holder = new Thread(() => { lock (Door) { held.Set(); Thread.Sleep(milliseconds); } }) { Name = "door-holder", IsBackground = true };
        holder.Start();
        held.Wait();
        lock (Door) { GC.KeepAlive(Door); }
        holder.Join();
    }
}

internal static class Program
{
    public static int Main(string[] args)
    {
        Thread.CurrentThread.Name = "workload-main";
        int scale = 1;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--scale") scale = int.Parse(args[i + 1]);
        // Work before the first prompt, for traces that start with the process.
        if (Array.IndexOf(args, "--startup-work") >= 0) Startup.Warm(150 * scale);
        if (Array.IndexOf(args, "--once") >= 0) { Round(scale); return 0; }
        using (var self = Process.GetCurrentProcess()) Console.WriteLine("READY " + self.Id);
        while (true)
        {
            var command = Console.ReadLine();
            if (command is null || command == "exit") return 0;
            if (command == "run") Round(scale);
            else if (command == "cpu") Orders.Checkout(300 * scale);
            else if (command == "locks") Locks(scale);
            Console.WriteLine("DONE");
        }
    }
    /// <summary>
    /// The lock of <see cref="Inventory"/> twice more, right after each other: by then it has been waited for before,
    /// which is when the desktop runtime reports a wait. Then the waits of a thread with a synchronization context.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Locks(int scale)
    {
        Inventory.Contend(60 * scale);
        Inventory.Contend(60 * scale);
        RelaySynchronizationContext.Run(60 * scale);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Round(int scale)
    {
        Orders.Checkout(450 * scale);
        Orders.Descend(6, 120 * scale);
        Inventory.Contend(120 * scale);
        Inventory.Nap(100 * scale);
        Failures.ThrowAndCatch(25);
        Catalog.LoadImages(24);
        Spans.PlaceOrder(40 * scale);
        Spans.Import(60 * scale);
        Waits.BlockOnTask(80 * scale);
        Waits.AwaitWork(100 * scale).GetAwaiter().GetResult();
    }
}

public static class Startup
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Warm(int milliseconds) => Orders.Hash(milliseconds);
}
