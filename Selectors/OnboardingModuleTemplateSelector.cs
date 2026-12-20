using Diarion.ViewModels;
using Microsoft.Maui.Controls;

namespace Diarion.Selectors;

/// <summary>
/// Picks the row template of the onboarding picker. One row asks a date of birth once it is ticked
/// (the cycle calendar, spec 24, A4) and carries a button, a date picker and two lines of text for
/// it; the other rows keep the plain template instead of each hiding that subtree.
/// </summary>
public class OnboardingModuleTemplateSelector : DataTemplateSelector
{
    public DataTemplate PlainTemplate { get; set; } = null!;
    public DataTemplate BirthDateTemplate { get; set; } = null!;

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        => item is OnboardingModule { BirthDate: not null } ? BirthDateTemplate : PlainTemplate;
}
