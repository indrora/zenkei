using Xunit;
using Zenkei.Editing;
using Zenkei.Models;
using Zenkei.Models.Markers;

namespace Zenkei.Tests;

/// <summary>
/// The tracker turns plain model edits into undo steps.  These tests use only model
/// objects and a controllable clock — no UI.
/// </summary>
public class DocumentChangeTrackerTests
{
    private readonly UndoStack _stack = new();
    private readonly DocumentChangeTracker _tracker;
    private readonly TourDocument _doc = new();
    private readonly Scene _scene = new() { Id = "lobby", Title = "Lobby" };
    private int  _untrackedChanges;
    private long _now;

    public DocumentChangeTrackerTests()
    {
        _tracker = new DocumentChangeTracker(_stack, () => _untrackedChanges++) { Clock = () => _now };
        _doc.Scenes[_scene.Id] = _scene;
        _tracker.Attach(_doc);
    }

    /// <summary>Moves the clock past the merge window so the next edit is its own step.</summary>
    private void Pause() => _now += PropertyChangeAction.MergeWindowMs + 1;

    [Fact]
    public void PropertyEdit_IsRecorded_AndUndoRedoRestoreTheValues()
    {
        _scene.Title = "Grand Lobby";

        Assert.Equal(1, _stack.UndoCount);
        Assert.Equal("Edit Scene Title", _stack.UndoDescription);

        _stack.Undo();
        Assert.Equal("Lobby", _scene.Title);

        _stack.Redo();
        Assert.Equal("Grand Lobby", _scene.Title);
    }

    [Fact]
    public void SettingTheSameValue_RecordsNothing()
    {
        _scene.Title = "Lobby";

        Assert.False(_stack.CanUndo);
    }

    [Fact]
    public void RapidEditsToOneProperty_CollapseIntoOneStep()
    {
        // e.g. one PropertyChanged per keystroke
        foreach (var text in new[] { "L", "Lo", "Lou", "Loun", "Lounge" })
        {
            _now += 50;
            _scene.Title = text;
        }

        Assert.Equal(1, _stack.UndoCount);
        _stack.Undo();
        Assert.Equal("Lobby", _scene.Title); // back to the value before the burst
        _stack.Redo();
        Assert.Equal("Lounge", _scene.Title);
    }

    [Fact]
    public void EditsSeparatedByAPause_AreSeparateSteps()
    {
        _scene.Title = "One";
        Pause();
        _scene.Title = "Two";

        Assert.Equal(2, _stack.UndoCount);
        _stack.Undo();
        Assert.Equal("One", _scene.Title);
    }

    [Fact]
    public void EditsToDifferentProperties_NeverMerge()
    {
        _scene.Title = "One";
        _scene.Description = "A room";

        Assert.Equal(2, _stack.UndoCount);
    }

    [Fact]
    public void SealingTheStack_EndsABurst()
    {
        _scene.Title = "One";
        _stack.Seal(); // what the canvas does when a drag ends
        _scene.Title = "Two";

        Assert.Equal(2, _stack.UndoCount);
    }

    [Fact]
    public void DiscreteChoices_DoNotMerge_EvenWhenImmediate()
    {
        var marker = new InfoMarker();
        _scene.Markers.Add(marker);

        marker.Marker = "star";
        marker.Marker = "flag";

        // add + two icon changes
        Assert.Equal(3, _stack.UndoCount);
        _stack.Undo();
        Assert.Equal("star", marker.Marker);
    }

    [Fact]
    public void MarkerDrag_IsOneMoveStep_ThatRestoresTheStartPosition()
    {
        var start  = new YawPitch(0.1, 1.2);
        var marker = new InfoMarker { Coords = start };
        _scene.Markers.Add(marker);
        _stack.Seal();

        for (var i = 1; i <= 10; i++)
        {
            _now += 16; // one frame
            marker.Coords = new YawPitch(0.1 + i * 0.01, 1.2);
        }

        Assert.Equal(2, _stack.UndoCount); // add + move
        Assert.Equal("Move Marker", _stack.UndoDescription);

        _stack.Undo();
        Assert.Equal(start, marker.Coords);
    }

    [Fact]
    public void EditingPositionInDegrees_IsRecordedOnceThroughCoords()
    {
        var marker = new InfoMarker { Coords = new YawPitch(0, Math.PI / 2) };
        _scene.Markers.Add(marker);
        _stack.Seal();

        marker.Position = new YawPitch(90, 45); // the PropertyGrid edits degrees

        Assert.Equal(2, _stack.UndoCount);
        Assert.Equal(0, _untrackedChanges); // Position itself is [UndoIgnored]
        _stack.Undo();
        Assert.Equal(new YawPitch(0, Math.PI / 2), marker.Coords);
    }

    [Fact]
    public void AddingAMarker_IsUndoable_AndRedoReturnsTheSameObject()
    {
        var marker = new SceneMarker { TargetScene = "roof" };
        _scene.Markers.Add(marker);

        Assert.Equal("Add Marker", _stack.UndoDescription);

        _stack.Undo();
        Assert.Empty(_scene.Markers);

        _stack.Redo();
        Assert.Same(marker, Assert.Single(_scene.Markers));
    }

    [Fact]
    public void RemovingAMarker_IsUndoable_AndComesBackAtItsOldIndex()
    {
        var a = new InfoMarker { Text = "a" };
        var b = new InfoMarker { Text = "b" };
        var c = new InfoMarker { Text = "c" };
        _scene.Markers.Add(a);
        _scene.Markers.Add(b);
        _scene.Markers.Add(c);

        _scene.Markers.Remove(b);
        Assert.Equal("Delete Marker", _stack.UndoDescription);

        _stack.Undo();
        Assert.Equal([a, b, c], _scene.Markers);
    }

    [Fact]
    public void MarkersAddedAfterAttach_AreTracked()
    {
        var marker = new InfoMarker { Text = "old" };
        _scene.Markers.Add(marker);

        marker.Text = "new";

        Assert.Equal("Edit Marker Text", _stack.UndoDescription);
        _stack.Undo();
        Assert.Equal("old", marker.Text);
    }

    [Fact]
    public void ARestoredMarker_KeepsBeingTracked()
    {
        var marker = new InfoMarker { Text = "old" };
        _scene.Markers.Add(marker);
        _scene.Markers.Remove(marker);
        _stack.Undo(); // marker is back

        marker.Text = "new";

        Assert.Equal("Edit Marker Text", _stack.UndoDescription);
    }

    [Fact]
    public void ChangesMadeByUndoItself_AreNotRecorded_ButLaterEditsDiffCorrectly()
    {
        _scene.Title = "One";
        _stack.Undo();                 // Title back to "Lobby" — must not push a step
        Assert.Equal(0, _stack.UndoCount);
        Assert.Equal(1, _stack.RedoCount);

        Pause();
        _scene.Title = "Two";          // old value must be "Lobby", not "One"
        _stack.Undo();
        Assert.Equal("Lobby", _scene.Title);
    }

    [Fact]
    public void TourLevelObjects_AreTracked()
    {
        _doc.Information.Title = "My Tour";
        _doc.Default.HFov = 90;
        _doc.Default.FirstScene = "lobby";

        Assert.Equal(3, _stack.UndoCount);
        _stack.Undo();
        _stack.Undo();
        _stack.Undo();
        Assert.Equal("Untitled Tour", _doc.Information.Title);
        Assert.Equal(120.0, _doc.Default.HFov);
        Assert.Null(_doc.Default.FirstScene);
    }

    [Fact]
    public void ActionsCarryTheirSceneAndMarker_ForRevealAfterUndo()
    {
        IUndoableAction? applied = null;
        _stack.Applied += (a, _) => applied = a;
        var marker = new InfoMarker();
        _scene.Markers.Add(marker);
        Pause();
        marker.Text = "hello";

        _stack.Undo();

        Assert.Same(_scene, applied?.Scene);
        Assert.Same(marker, applied?.Marker);
    }

    [Fact]
    public void ChangeToAnUntrackedProperty_FlagsTheDocument_ButIsNotAStep()
    {
        // Scene.Id only changes inside the (separately recorded) rename operation; if
        // anything else ever sets it, the document must at least become dirty.
        _scene.Id = "foyer";

        Assert.False(_stack.CanUndo);
        Assert.Equal(1, _untrackedChanges);
    }

    [Fact]
    public void UntrackedChangesInsideExecute_AreLeftToTheExecutedAction()
    {
        _stack.Execute(new DelegateAction("Rename Scene",
            redo: () => _scene.Id = "foyer",
            undo: () => _scene.Id = "lobby"));

        Assert.Equal(0, _untrackedChanges);
        Assert.Equal(1, _stack.UndoCount);
        _stack.Undo();
        Assert.Equal("lobby", _scene.Id);
    }

    [Fact]
    public void Detach_StopsRecording()
    {
        _tracker.Detach();

        _scene.Title = "Changed";
        _scene.Markers.Add(new InfoMarker());

        Assert.False(_stack.CanUndo);
    }

    [Fact]
    public void Attach_SwitchesToTheNewDocument()
    {
        var other = new TourDocument();
        var otherScene = new Scene { Id = "roof", Title = "Roof" };
        other.Scenes[otherScene.Id] = otherScene;

        _tracker.Attach(other);
        _scene.Title = "ignored";      // old document: no longer watched
        otherScene.Title = "Rooftop";  // new document: watched

        Assert.Equal(1, _stack.UndoCount);
        _stack.Undo();
        Assert.Equal("Roof", otherScene.Title);
        Assert.Equal("ignored", _scene.Title);
    }

    [Fact]
    public void ScenesAddedLater_AreTracked_OnceRegistered()
    {
        var added = new Scene { Id = "roof", Title = "Roof" };
        _tracker.TrackScene(added);

        added.Title = "Rooftop";

        Assert.Equal("Edit Scene Title", _stack.UndoDescription);
    }
}
