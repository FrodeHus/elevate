namespace Elevate.App.ViewModels;

/// <summary>A step that acts on the bulk selection, on the review page. Port of the macOS <c>SelectionStep</c>.</summary>
public enum SelectionStep
{
    SaveProfile,
}

/// <summary>Steps on the review page. Port of the <c>SelectionStep</c> extension in <c>AppModel+Selection.swift</c>.</summary>
public sealed partial class AppModel
{
    private SelectionStep? _selectionStep;
    private bool _selectionStepReturnsToList;

    public static string Title(SelectionStep step) => step switch
    {
        _ => "Save as profile",
    };

    /// <summary>A step that acts on the selection, drawn in place of the review page.</summary>
    public SelectionStep? SelectionStep => _selectionStep;

    /// <summary>Opens a step on the review page, from the role list or the review page itself.</summary>
    public void OpenSelectionStep(SelectionStep step)
    {
        _selectionStepReturnsToList = !_reviewingSelection;
        _reviewingSelection = true;
        _selectionStep = step;
        Touch();
    }

    /// <summary>One Back step: to the review page, or to the list the step was opened from. Checks stay as they were.</summary>
    public void CloseSelectionStep()
    {
        _selectionStep = null;
        if (_selectionStepReturnsToList)
        {
            _reviewingSelection = false;
        }

        Touch();
    }
}
