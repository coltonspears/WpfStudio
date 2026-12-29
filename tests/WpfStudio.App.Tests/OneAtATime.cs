// The tests open windows. The keyboard focus, the active window and the one Application of the process belong to one test at a time,
// and a control looks its resources up in that Application whatever thread it is on.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
