namespace CloudShell.Components;

/// <summary>Scoped editor state shared by shell navigation and environment selection.</summary>
public sealed class UnsavedChangesState
{
    private readonly HashSet<Editor> editors = [];
    // A circuit has one login and one admitted destination. Store only explicitly
    // retained non-secret registration models, never arbitrary editor state.
    private readonly Dictionary<(Type Model, string Route, string Id), string> drafts = [];
    internal void KeepDraft((Type, string, string) key, string snapshot)
    {
        drafts.Remove(key);
        if (drafts.Count >= 20) drafts.Remove(drafts.Keys.First());
        drafts.Add(key, snapshot);
    }

    internal string? TakeDraft((Type, string, string) key) =>
        drafts.Remove(key, out var snapshot) ? snapshot : null;

    public void ClearDrafts()
    {
        drafts.Clear();
        foreach (var editor in editors) editor.RetainOnDispose = false;
    }

    public bool HasRetainedDrafts => drafts.Count > 0;
    public bool CanKeepDraft => PendingEditors is [{ CanKeepDraft: true }] && !IsBusy;

    private long revision;
    public event Action? Changed;
    public bool HasChanges => editors.Any(editor => editor.IsDirty || editor.IsBusy);
    public bool IsBusy => editors.Any(editor => editor.IsBusy);
    public IReadOnlyList<string> EditorNames => editors.Where(editor => editor.IsDirty || editor.IsBusy)
        .Select(editor => editor.Name).Distinct().ToArray();

    public IReadOnlyList<Editor> PendingEditors => editors.Where(editor => editor.IsDirty || editor.IsBusy).ToArray();

    public Editor Register(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var editor = new Editor(this, name);
        editors.Add(editor);
        return editor;
    }

    /// <summary>Never clears drafts: actual navigation disposes their editors.</summary>
    public Task<bool> ConfirmNavigationAsync(Func<CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken = default) =>
        ConfirmNavigationAsync(confirm, cancellationToken, leavingCircuit: false);

    /// <summary>Leaving the circuit also discards previously retained registration drafts.</summary>
    public async Task<bool> ConfirmNavigationAsync(Func<CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken, bool leavingCircuit)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasChanges && !(leavingCircuit && HasRetainedDrafts)) return true;
        var before = revision;
        if (!await confirm(cancellationToken)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        // A newly dirty editor or save started while the confirmation was open
        // must not be discarded by approval of an older snapshot.
        return !IsBusy && (before == revision || !HasChanges);
    }

    public async Task<bool> ConfirmDepartureAsync(Func<CancellationToken, Task<Departure>> confirm,
        CancellationToken cancellationToken = default)
    {
        foreach (var editor in editors) editor.RetainOnDispose = false;
        var choice = Departure.Stay;
        if (!await ConfirmNavigationAsync(async token =>
            (choice = await confirm(token)) != Departure.Stay, cancellationToken)) return false;
        if (choice == Departure.KeepDraft && HasChanges)
        {
            if (!CanKeepDraft) return false;
            PendingEditors[0].RetainOnDispose = true;
        }
        return true;
    }

    public enum Departure { Stay, Discard, KeepDraft }

    private void NotifyChanged() { revision++; Changed?.Invoke(); }

    public sealed class Editor : IDisposable
    {
        private readonly UnsavedChangesState owner;
        private bool disposed;
        internal Editor(UnsavedChangesState owner, string name) { this.owner = owner; Name = name; }
        public string Name { get; }
        public bool IsDirty { get; private set; }
        public bool IsBusy { get; private set; }
        private Action? KeepDraft;
        internal bool RetainOnDispose { get; set; }
        internal bool CanKeepDraft => KeepDraft is not null;

        internal void UpdateRegistration(bool dirty, bool busy, Action? keepDraft)
        {
            if (disposed) return;
            var changed = CanKeepDraft != (keepDraft is not null);
            KeepDraft = keepDraft;
            if (changed && IsDirty == dirty && IsBusy == busy) owner.NotifyChanged();
            Update(dirty, busy);
        }

        public IReadOnlyList<UnsavedFieldChange> Changes { get; private set; } = [];

        public void Update(bool isDirty, bool isBusy = false) => SetState(isDirty, isBusy, []);

        public void UpdateChanges(IEnumerable<UnsavedFieldChange> changes, bool isBusy = false)
        {
            var snapshot = changes.ToArray();
            SetState(snapshot.Length > 0, isBusy, snapshot);
        }

        private void SetState(bool isDirty, bool isBusy, UnsavedFieldChange[] changes)
        {
            if (disposed || (IsDirty == isDirty && IsBusy == isBusy && Changes.SequenceEqual(changes))) return;
            IsDirty = isDirty; IsBusy = isBusy;
            Changes = Array.AsReadOnly(changes);
            owner.NotifyChanged();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.editors.Remove(this);
            if (RetainOnDispose) KeepDraft?.Invoke();
            if (IsDirty || IsBusy) owner.NotifyChanged();
        }
    }
}

/// <summary>A display-safe description. Values are omitted unless explicitly approved for display.</summary>
public sealed record UnsavedFieldChange(string Field, string? SavedValue = null, string? ProposedValue = null)
{
    public static void Compare<T>(ICollection<UnsavedFieldChange> changes, string field, T saved, T proposed,
        bool showValues = false)
    {
        if (EqualityComparer<T>.Default.Equals(saved, proposed)) return;
        changes.Add(showValues
            ? new(field, Format(saved), Format(proposed))
            : new(field));
    }

    private static string Format<T>(T value) => string.IsNullOrEmpty(value?.ToString()) ? "(empty)" : value!.ToString()!;
}
