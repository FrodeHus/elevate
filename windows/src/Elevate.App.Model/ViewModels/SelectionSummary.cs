namespace Elevate.App.ViewModels;

/// <summary>
/// The bulk selection in numbers: what is checked, how much of it the search or filters keep out
/// of view, and how much a bulk activation would act on (the rest is already active or on its way).
/// </summary>
public readonly record struct SelectionSummary(int Selected, int Hidden, int Ready)
{
    public string Text => Hidden > 0 ? $"{Selected} selected · {Hidden} hidden · {Ready} ready" : $"{Selected} selected · {Ready} ready";
}
