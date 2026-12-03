namespace CloudShell.Components;

/// <summary>Scoped editor state shared by shell navigation and environment selection.</summary>
public sealed class UnsavedChangesState
{
    private readonly HashSet<Editor> editors = [];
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
    public async Task<bool> ConfirmNavigationAsync(Func<CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasChanges) return true;
        var before = revision;
        if (!await confirm(cancellationToken)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        // A newly dirty editor or save started while the confirmation was open
        // must not be discarded by approval of an older snapshot.
        return !IsBusy && (before == revision || !HasChanges);
    }

    private void NotifyChanged() { revision++; Changed?.Invoke(); }

    public sealed class Editor : IDisposable
    {
        private readonly UnsavedChangesState owner;
        private bool disposed;
        internal Editor(UnsavedChangesState owner, string name) { this.owner = owner; Name = name; }
        public string Name { get; }
        public bool IsDirty { get; private set; }
        public bool IsBusy { get; private set; }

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
