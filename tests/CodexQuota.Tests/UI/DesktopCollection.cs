namespace CodexQuota.Tests.UI;

// A WinForms popup hides when another top-level window becomes active. Keep these
// STA tests off other desktop test threads, while pure model tests remain parallel.
[CollectionDefinition("Desktop", DisableParallelization = true)]
public sealed class DesktopCollection { }
