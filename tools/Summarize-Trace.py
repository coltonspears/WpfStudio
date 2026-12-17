#!/usr/bin/env python3
"""Says where one thread's time went in a recorded trace, as text that a build log can hold.

The input is a Speedscope file made by `dotnet-trace convert --format Speedscope` from a `.nettrace` recording with
sampled stacks. The thread is chosen by a method that appears on its stack, the UI thread by default.

    python tools/Summarize-Trace.py start.speedscope.json
    python tools/Summarize-Trace.py start.speedscope.json --thread-with "ShellSmokeTests" --min-ms 10

Three tables are printed for the chosen thread, and one line for every other thread that ran managed code:

  call tree      Top down, with the time under each call. A call that only passes on to one callee is left out unless it
                 is this application's code, so the tree shows where time divides.
  by our code    Each sample is given to the deepest method of this application on its stack. A view's
                 InitializeComponent therefore carries what loading its markup cost, and a property getter carries
                 what it made the framework do.
  by method      Time in each method itself. Native code and time compiling a method count for the managed caller.

Times are wall-clock milliseconds from samples about a millisecond apart, and recording slows the process down, so read
them as shares of the whole and not as what an unrecorded run takes.
"""
import argparse
import json
import re
import sys
from collections import defaultdict

PSEUDO = {"UNMANAGED_CODE_TIME", "CPU_TIME"}
# A thread whose innermost managed call is one of these is waiting, not working.
WAITING = ("GetMessage", "MsgWaitForMultipleObjects", "WaitHandle.", "WaitOneNoCheck", "Monitor.Wait", "LowLevelLifoSemaphore",
           "LowLevelMonitor", "Thread.Sleep", "SemaphoreSlim.Wait", "ManualResetEventSlim.Wait", "SpinThenBlockingWait",
           "WaitForSignal", "GetQueuedCompletionStatus", "PollGCDispatch", "WaitForMultipleObjects", "SleepInternal",
           "WaitAny", "WaitAll", "Thread.Join", "ReadFile", "ConnectNamedPipe", "Interop+Kernel32.Read", "WaitForExit",
           "WaitForSingleObject", "IOCompletionPoller", "TimerThread", "GateThread")


class Node:
    __slots__ = ("frame", "parent", "children", "self_ms", "total_ms")

    def __init__(self, frame, parent):
        self.frame, self.parent, self.children, self.self_ms, self.total_ms = frame, parent, {}, 0.0, 0.0


def short(name):
    """module!Namespace.Type.Method(class A,class B) becomes Namespace.Type.Method."""
    name = name.split("!", 1)[-1]
    return re.sub(r"\(.*\)$", "", name)


def build(profile, start, end):
    """The thread's call tree between two times, from its open and close events."""
    root, node, last = Node(-1, None), None, None
    node = root
    for event in profile["events"]:
        at = event["at"]
        if last is not None:
            lo, hi = max(last, start), min(at, end)
            if hi > lo:
                node.self_ms += hi - lo
        last = at
        if event["type"] == "O":
            child = node.children.get(event["frame"])
            if child is None:
                child = node.children[event["frame"]] = Node(event["frame"], node)
            node = child
        elif node.parent is not None:
            node = node.parent
    stack = [(root, False)]
    while stack:
        current, done = stack.pop()
        if done:
            current.total_ms = current.self_ms + sum(child.total_ms for child in current.children.values())
        else:
            stack.append((current, True))
            stack.extend((child, False) for child in current.children.values())
    return root


def walk(root):
    stack = [root]
    while stack:
        current = stack.pop()
        yield current
        stack.extend(current.children.values())


def first_open(profile, names, text):
    for event in profile["events"]:
        if event["type"] == "O" and text in names[event["frame"]]:
            return event["at"]
    return None


def is_waiting(node, names):
    """True for a sample whose innermost managed frame is a wait."""
    managed = node.parent if node.frame >= 0 and names[node.frame] in PSEUDO else node
    return managed is not None and managed.frame >= 0 and any(word in names[managed.frame] for word in WAITING)


def busy_ms(root, names):
    return sum(node.self_ms for node in walk(root) if node.self_ms and not is_waiting(node, names))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("trace", help="a .speedscope.json file from dotnet-trace convert")
    parser.add_argument("--thread-with", default="WpfStudio.App.App.", help="choose the thread that has this text in a method on its stack")
    parser.add_argument("--ours", default="wpfstudio", help="module name prefix of this application's code, lower case")
    parser.add_argument("--from", dest="start", default=None, help="start at the first call of a method with this text in its name")
    parser.add_argument("--for-ms", type=float, default=None, help="with --from: stop this many milliseconds later")
    parser.add_argument("--min-ms", type=float, default=20.0, help="leave out calls under this many milliseconds")
    parser.add_argument("--rows", type=int, default=45, help="rows in each of the two flat tables")
    arguments = parser.parse_args()

    with open(arguments.trace, encoding="utf-8") as file:
        document = json.load(file)
    names = [frame["name"] for frame in document["shared"]["frames"]]
    ours = [name.lower().startswith(arguments.ours) and "!" in name for name in names]

    chosen, best = None, -1.0
    for profile in document["profiles"]:
        used = {event["frame"] for event in profile["events"] if event["type"] == "O"}
        if any(arguments.thread_with in names[frame] for frame in used) and len(profile["events"]) > best:
            chosen, best = profile, len(profile["events"])
    if chosen is None:
        sys.exit(f"No thread has '{arguments.thread_with}' on its stack. Threads: " + ", ".join(profile["name"] for profile in document["profiles"][:40]))

    start, end = chosen["startValue"], chosen["endValue"]
    if arguments.start:
        opened = first_open(chosen, names, arguments.start)
        if opened is None:
            sys.exit(f"The chosen thread never calls a method with '{arguments.start}' in its name.")
        start = opened
        if arguments.for_ms:
            end = min(end, start + arguments.for_ms)

    root = build(chosen, start, end)
    total, busy = root.total_ms, busy_ms(root, names)
    print(f"{chosen['name']}: {end - start:,.0f} ms looked at, {busy:,.0f} ms of it working and {total - busy:,.0f} ms waiting")
    print()

    # Call tree. A call with one callee that takes nearly all of its time is passed over unless it is our code.
    print(f"call tree (calls of {arguments.min_ms:g} ms or more)")
    print("      ms  call")
    stack = [(child, 0) for child in sorted(root.children.values(), key=lambda item: item.total_ms)]
    while stack:
        node, depth = stack.pop()
        if node.total_ms < arguments.min_ms:
            continue
        name = names[node.frame]
        shown = [child for child in node.children.values() if child.total_ms >= arguments.min_ms]
        passes_on = len(shown) == 1 and shown[0].total_ms >= 0.95 * node.total_ms
        if name in PSEUDO or name.startswith(("Process", "(Non-Activities)", "Threads", "Thread (")):
            visible = False
        else:
            visible = ours[node.frame] or not passes_on
        if visible:
            waiting = "  (waiting)" if not shown and is_waiting(node, names) else ""
            print(f"{node.total_ms:8,.0f}  {'  ' * min(depth, 30)}{short(name)}{waiting}")
        stack.extend((child, depth + (1 if visible else 0)) for child in sorted(shown, key=lambda item: item.total_ms))
    print()

    by_ours, by_method = defaultdict(float), defaultdict(float)
    for node in walk(root):
        if not node.self_ms or is_waiting(node, names):
            continue
        managed = node.parent if node.frame >= 0 and names[node.frame] in PSEUDO else node
        if managed is not None and managed.frame >= 0:
            by_method[short(names[managed.frame])] += node.self_ms
        owner = node
        while owner is not None and (owner.frame < 0 or not ours[owner.frame]):
            owner = owner.parent
        by_ours[short(names[owner.frame]) if owner is not None else "(no code of ours on the stack)"] += node.self_ms

    for title, table in (("by our code: time under the deepest method of ours on the stack, waits left out", by_ours),
                         ("by method: time in the method itself, waits left out", by_method)):
        print(title)
        print("      ms   share  method")
        for name, milliseconds in sorted(table.items(), key=lambda item: -item[1])[:arguments.rows]:
            print(f"{milliseconds:8,.0f}  {100 * milliseconds / busy if busy else 0:5.1f}%  {name}")
        print()

    # A sample in native code may be a wait that has no managed name, so another thread's work is given in two parts.
    print("other threads with 20 ms or more in managed code in the same time")
    print(" managed    native  thread · its busiest method of ours")
    rows = []
    for profile in document["profiles"]:
        if profile is chosen:
            continue
        other = build(profile, start, end)
        managed = native = 0.0
        mine = defaultdict(float)
        for node in walk(other):
            if node.frame >= 0 and ours[node.frame]:
                mine[short(names[node.frame])] = max(mine[short(names[node.frame])], node.total_ms)
            if not node.self_ms or is_waiting(node, names):
                continue
            if node.frame >= 0 and names[node.frame] == "UNMANAGED_CODE_TIME":
                native += node.self_ms
            else:
                managed += node.self_ms
        if managed >= 20:
            rows.append((managed, native, profile["name"], max(mine.items(), key=lambda item: item[1])[0] if mine else "(none)"))
    for managed, native, name, top in sorted(rows, reverse=True)[:25]:
        print(f"{managed:8,.0f}  {native:8,.0f}  {name} · {top}")

if __name__ == "__main__":
    main()
