namespace Raint.Core;

public sealed record AnimationFrame(Guid Id, Document Document, int Exposure);

public sealed class AnimationProject
{
    public const int FrameLimit = 240;
    public const int ExposureLimit = 120;
    private sealed record State(AnimationFrame[] Frames, int Fps, bool Loop, Guid Active);
    private State state;
    private State? saved;
    private readonly List<State> undo = new();
    private readonly List<State> redo = new();

    public AnimationProject(Document first) : this(new[] { new AnimationFrame(Guid.NewGuid(), first, 1) }, 12, true, 0) { }

    internal AnimationProject(AnimationFrame[] frames, int fps, bool loop, int active)
    {
        if (frames.Length is < 1 or > FrameLimit || fps is < 1 or > 60 || active < 0 || active >= frames.Length ||
            frames.Any(f => f.Id == Guid.Empty || f.Exposure is < 1 or > ExposureLimit ||
                f.Document.Width != frames[0].Document.Width || f.Document.Height != frames[0].Document.Height) ||
            frames.Select(f => f.Id).Distinct().Count() != frames.Length)
            throw new InvalidDataException("Invalid animation frames or timing.");
        state = new(frames, fps, loop, frames[active].Id);
        ActiveId = state.Active;
        saved = state;
    }

    public Guid ActiveId { get; private set; }
    public int Index => Array.FindIndex(state.Frames, f => f.Id == ActiveId);
    public AnimationFrame Current => state.Frames[Index];
    public IReadOnlyList<AnimationFrame> Frames => state.Frames;
    public int Fps => state.Fps;
    public bool Loop => state.Loop;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public bool Modified => saved == null || !ReferenceEquals(state.Frames, saved.Frames) || Fps != saved.Fps ||
        Loop != saved.Loop || Frames.Any(f => f.Document.Modified);
    public int Ticks => state.Frames.Sum(f => f.Exposure);

    public int AtTick(int tick)
    {
        int remaining = Loop ? Math.Max(0, tick) % Ticks : Math.Clamp(tick, 0, Ticks - 1);
        for (int i = 0; i < Frames.Count; i++)
        {
            remaining -= Frames[i].Exposure;
            if (remaining < 0) return i;
        }
        return Frames.Count - 1;
    }

    public bool Select(int index)
    {
        if (index < 0 || index >= Frames.Count || index == Index) return false;
        ActiveId = Frames[index].Id;
        return true;
    }

    public void Add(bool duplicate)
    {
        if (Frames.Count >= FrameLimit) return;
        var list = Frames.ToList();
        var current = Current;
        var doc = duplicate ? current.Document.Snapshot() :
            new Document(current.Document.Width, current.Document.Height, current.Document.Paper, current.Document.Dpi);
        var frame = new AnimationFrame(Guid.NewGuid(), doc, duplicate ? current.Exposure : 1);
        list.Insert(Index + 1, frame);
        Apply(state with { Frames = list.ToArray(), Active = frame.Id });
    }

    public void Remove()
    {
        if (Frames.Count == 1) return;
        var list = Frames.ToList();
        int index = Index;
        list.RemoveAt(index);
        Apply(state with { Frames = list.ToArray(), Active = list[Math.Min(index, list.Count - 1)].Id });
    }

    public void Move(int direction)
    {
        int from = Index, to = from + direction;
        if (to < 0 || to >= Frames.Count) return;
        var list = (AnimationFrame[])state.Frames.Clone();
        (list[from], list[to]) = (list[to], list[from]);
        Apply(state with { Frames = list, Active = ActiveId });
    }

    public void SetExposure(int ticks)
    {
        if (ticks < 1 || ticks > ExposureLimit || Current.Exposure == ticks) return;
        var list = (AnimationFrame[])state.Frames.Clone();
        list[Index] = Current with { Exposure = ticks };
        Apply(state with { Frames = list, Active = ActiveId });
    }

    public void SetTiming(int fps, bool loop)
    {
        if (fps < 1 || fps > 60 || fps == Fps && loop == Loop) return;
        Apply(state with { Fps = fps, Loop = loop, Active = ActiveId });
    }

    public void ChangeCanvases(Action<Document> change)
    {
        var frames = Frames.Select(frame =>
        {
            var document = frame.Document.Snapshot();
            change(document);
            document.ClearHistory();
            return frame with { Document = document };
        }).ToArray();
        Apply(state with { Frames = frames, Active = ActiveId });
    }

    public void Undo()
    {
        if (!CanUndo) return;
        redo.Add(state with { Active = ActiveId });
        Restore(undo[^1]);
        undo.RemoveAt(undo.Count - 1);
    }

    public void Redo()
    {
        if (!CanRedo) return;
        undo.Add(state with { Active = ActiveId });
        Restore(redo[^1]);
        redo.RemoveAt(redo.Count - 1);
    }

    private void Apply(State next)
    {
        undo.Add(state with { Active = ActiveId });
        if (undo.Count > 50) undo.RemoveAt(0);
        redo.Clear();
        Restore(next);
    }

    private void Restore(State next)
    {
        state = next;
        ActiveId = next.Active;
    }

    public void MarkSaved()
    {
        saved = state;
        foreach (var frame in Frames) frame.Document.MarkSaved();
    }

    public AnimationProject Snapshot() => new(Frames.Select(f => f with { Document = f.Document.Snapshot() }).ToArray(), Fps, Loop, Index);
}
