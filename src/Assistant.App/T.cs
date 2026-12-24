using System.Windows.Markup;
using Assistant.Core;

namespace Assistant.App;

/// <summary>A text in the interface's language, for XAML: Text="{app:T 'Send', 'Изпрати'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string english, string bulgarian) : MarkupExtension
{
    [ConstructorArgument("english")] public string English { get; set; } = english;
    [ConstructorArgument("bulgarian")] public string Bulgarian { get; set; } = bulgarian;

    public override object ProvideValue(IServiceProvider serviceProvider) => Ui.T(English, Bulgarian);
}
