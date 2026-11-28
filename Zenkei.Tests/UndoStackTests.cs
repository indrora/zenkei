using Xunit;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Tests;

/// <summary>Behaviour of <see cref="UndoStack"/> on its own, using a scripted action.</summary>
public class UndoStackTests
{
    /// <summary>Appends "+name" / "-name" to a shared log so tests can assert call order.</summary>
    private sealed class FakeAction(string name, List<string> log) : IUndoableAction
    {
        public string Description => name;
        public bool MergeWithNext { get; init; }
        public bool ThrowOnUndo   { get; init; }
        public int  MergedCount   { get; private set; }

        public void Undo()
        {
            if (ThrowOnUndo) throw new InvalidOperationException("boom");
            log.Add("-" + name);
        }

        public void Redo() => log.Add("+" + name);

        public bool TryMerge(IUndoableAction next)
        {
            if (!MergeWithNext) return false;
            MergedCount++;
            return true;
        }

        public Scene? Scene => null;
        public MarkerBase? Marker => null;
    }

    private readonly List<string> _log = [];
    private FakeAction Action(string name) => new(name, _log);

    [Fact]
    public void NewStack_HasNothingToUndo_AndIsAtSavePoint()
    {
        var stack = new UndoStack();

        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.Null(stack.UndoDescription);
        Assert.True(stack.IsAtSavePoint);
        Assert.False(stack.Undo());
        Assert.False(stack.Redo());
    }

    [Fact]
    public void Push_RecordsWithoutRunning_AndUndoRedoRunInLifoOrder()
    {
        var stack = new UndoStack();
        stack.Push(Action("a"));
        stack.Push(Action("b"));

        Assert.Empty(_log); // Push only records an edit that already happened
        Assert.Equal("b", stack.UndoDescription);

        Assert.True(stack.Undo());
        Assert.True(stack.Undo());
        Assert.Equal(["-b", "-a"], _log);
        Assert.Equal("a", stack.RedoDescription);

        Assert.True(stack.Redo());
        Assert.True(stack.Redo());
        Assert.Equal(["-b", "-a", "+a", "+b"], _log);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void Execute_RunsTheAction_ThenRecordsIt()
    {
        var stack = new UndoStack();
        stack.Execute(Action("a"));

        Assert.Equal(["+a"], _log);
        Assert.True(stack.CanUndo);
    }

    [Fact]
    public void Push_AfterUndo_DiscardsRedoHistory()
    {
        var stack = new UndoStack();
        stack.Push(Action("a"));
        stack.Undo();
        stack.Push(Action("b"));

        Assert.False(stack.CanRedo);
        Assert.Equal(1, stack.UndoCount);
        Assert.Equal("b", stack.UndoDescription);
    }

    [Fact]
    public void Push_MergesIntoTop_UntilSealed()
    {
        var stack = new UndoStack();
        var first = new FakeAction("drag", _log) { MergeWithNext = true };
        stack.Push(first);
        stack.Push(Action("drag-frame-2"));
        stack.Push(Action("drag-frame-3"));

        Assert.Equal(1, stack.UndoCount);
        Assert.Equal(2, first.MergedCount);

        stack.Seal();
        stack.Push(Action("separate"));
        Assert.Equal(2, stack.UndoCount);
    }

    [Fact]
    public void Push_NeverMergesIntoAStepExposedByUndo()
    {
        var stack = new UndoStack();
        var first = new FakeAction("a", _log) { MergeWithNext = true };
        stack.Push(first);
        stack.Seal();            // keep "b" a separate step
        stack.Push(Action("b"));
        stack.Undo();            // "a" is on top again, and it would accept a merge

        stack.Push(Action("c"));

        Assert.Equal(0, first.MergedCount);
        Assert.Equal(2, stack.UndoCount);
    }

    [Fact]
    public void Group_CollectsPushesIntoOneStep_UndoneInReverse()
    {
        var stack = new UndoStack();
        using (stack.BeginGroup("Edit Project Settings"))
        {
            Assert.False(stack.CanUndo); // nothing can be undone mid-group
            stack.Push(Action("a"));
            stack.Push(Action("b"));
        }

        Assert.Equal(1, stack.UndoCount);
        Assert.Equal("Edit Project Settings", stack.UndoDescription);

        stack.Undo();
        Assert.Equal(["-b", "-a"], _log);
        stack.Redo();
        Assert.Equal(["-b", "-a", "+a", "+b"], _log);
    }

    [Fact]
    public void EmptyGroup_AddsNoStep()
    {
        var stack = new UndoStack();
        using (stack.BeginGroup("Nothing")) { }

        Assert.False(stack.CanUndo);
        Assert.True(stack.IsAtSavePoint);
    }

    [Fact]
    public void SuppressRecording_DropsPushes()
    {
        var stack = new UndoStack();
        using (stack.SuppressRecording())
        {
            Assert.True(stack.IsRecordingSuppressed);
            stack.Push(Action("a"));
        }

        Assert.False(stack.IsRecordingSuppressed);
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void PushesMadeWhileAnActionIsApplied_AreIgnored()
    {
        var stack = new UndoStack();
        // An action whose Undo causes a nested Push, as a tracker reacting to it would.
        var reentrant = new DelegateAction("a",
            redo: () => { },
            undo: () => stack.Push(Action("echo")));
        stack.Push(reentrant);

        stack.Undo();

        Assert.Equal(0, stack.UndoCount);
        Assert.Equal(1, stack.RedoCount);
    }

    [Fact]
    public void SavePoint_FollowsUndoAndRedo()
    {
        var stack = new UndoStack();
        stack.Push(Action("a"));
        Assert.False(stack.IsAtSavePoint);

        stack.MarkSaved();
        Assert.True(stack.IsAtSavePoint);

        stack.Undo();
        Assert.False(stack.IsAtSavePoint); // document is now older than the file

        stack.Redo();
        Assert.True(stack.IsAtSavePoint);

        stack.Undo();
        stack.Undo();                      // nothing left: still not the saved state
        Assert.False(stack.IsAtSavePoint);
    }

    [Fact]
    public void SavePoint_IsUnreachable_OnceHistoryForksBelowIt()
    {
        var stack = new UndoStack();
        stack.Push(Action("a"));
        stack.MarkSaved();
        stack.Undo();
        stack.Push(Action("b")); // "a" (the saved state) can never come back

        Assert.False(stack.IsAtSavePoint);
        stack.Undo();
        Assert.False(stack.IsAtSavePoint);
    }

    [Fact]
    public void MarkSaved_SealsTheTop_SoLaterEditsCannotHideInsideTheSavedStep()
    {
        var stack = new UndoStack();
        var saved = new FakeAction("typing", _log) { MergeWithNext = true };
        stack.Push(saved);
        stack.MarkSaved();

        stack.Push(Action("more typing"));

        Assert.Equal(0, saved.MergedCount);
        Assert.False(stack.IsAtSavePoint);
    }

    [Fact]
    public void Limit_DropsOldestSteps_AndLosesABottomSavePoint()
    {
        var stack = new UndoStack(limit: 2); // saved while empty
        stack.Push(Action("a"));
        stack.Push(Action("b"));
        stack.Push(Action("c"));

        Assert.Equal(2, stack.UndoCount);

        stack.Undo();
        stack.Undo();
        // "a" was dropped, so the document still differs from what was saved.
        Assert.False(stack.CanUndo);
        Assert.False(stack.IsAtSavePoint);
    }

    [Fact]
    public void Clear_ResetsHistoryAndSavePoint()
    {
        var stack = new UndoStack();
        stack.Push(Action("a"));
        stack.Undo();
        stack.Clear();

        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.True(stack.IsAtSavePoint);
    }

    [Fact]
    public void FailingAction_ClearsHistory_ReportsFailure_AndNeverLooksSaved()
    {
        var stack = new UndoStack();
        Exception? reported = null;
        stack.Failed += ex => reported = ex;
        stack.Push(Action("a"));
        stack.Push(new FakeAction("bad", _log) { ThrowOnUndo = true });

        Assert.False(stack.Undo());

        Assert.IsType<InvalidOperationException>(reported);
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.False(stack.IsApplying);
        Assert.False(stack.IsAtSavePoint);
    }

    [Fact]
    public void Changed_IsRaised_ForEveryHistoryChange()
    {
        var stack = new UndoStack();
        var changes = 0;
        stack.Changed += (_, _) => changes++;

        stack.Push(Action("a"));
        stack.Undo();
        stack.Redo();
        stack.MarkSaved();
        stack.Clear();

        Assert.Equal(5, changes);
    }

    [Fact]
    public void Applied_ReportsTheActionAndDirection()
    {
        var stack = new UndoStack();
        var seen = new List<(string, bool)>();
        stack.Applied += (a, wasUndo) => seen.Add((a.Description, wasUndo));
        stack.Push(Action("a"));

        stack.Undo();
        stack.Redo();

        Assert.Equal([("a", true), ("a", false)], seen);
    }
}
