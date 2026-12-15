namespace Elevate.App.ViewModels;

/// <summary>A step that acts on the bulk selection, on the review page. Port of the macOS <c>SelectionStep</c>.</summary>
public enum SelectionStep
{
    SaveProfile,
    Activate,
}

/// <summary>Steps on the review page. Port of the <c>SelectionStep</c> extension in <c>AppModel+Selection.swift</c>.</summary>
public sealed partial class AppModel
{
    private SelectionStep? _selectionStep;
    private bool _selectionStepReturnsToList;

    public static string Title(SelectionStep step) => step switch
    {
        ViewModels.SelectionStep.Activate => "Activate",
        _ => "Save as profile",
    };

    /// <summary>The step is sending: Back waits for it.</summary>
    public bool SelectionStepBusy { get; set; }

    /// <summary>The step has sent something: Back leaves select mode rather than returning to the checks.</summary>
    public bool SelectionStepFinished { get; set; }

    /// <summary>A step that acts on the selection, drawn in place of the review page.</summary>
    public SelectionStep? SelectionStep => _selectionStep;

    /// <summary>Opens a step on the review page, from the role list or the review page itself.</summary>
    public void OpenSelectionStep(SelectionStep step)
    {
        // A step still sending stays as it is: nothing is sent twice.
        if (SelectionStepBusy)
        {
            _reviewingSelection = true;
            Touch();
            return;
        }

        SelectionStepFinished = false;
        _selectionStepReturnsToList = !_reviewingSelection;
        _reviewingSelection = true;
        _selectionStep = step;
        Touch();
    }

    /// <summary>
    /// One Back step: to the review page, or to the list the step was opened from, checks as they
    /// were. Never while the step is sending; once it has sent, the selection is done with.
    /// </summary>
    public void CloseSelectionStep()
    {
        if (SelectionStepBusy)
        {
            return;
        }

        if (SelectionStepFinished)
        {
            SelectMode = false;
            return;
        }

        _selectionStep = null;
        if (_selectionStepReturnsToList)
        {
            _reviewingSelection = false;
        }

        Touch();
    }
}
