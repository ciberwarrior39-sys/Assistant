using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Assistant.Core;

namespace Assistant.App;

/// <summary>
/// "Solve with cloud chat": the text read off the screenshot, shown before anything is sent. The user can fix
/// what was misread, or cancel. Only the question and this text go to the cloud; the screenshot never does.
/// </summary>
public sealed class CloudConfirmItem(string question, string screenText) : INotifyPropertyChanged
{
    string questionText = question;
    string text = screenText;
    string outcome = "";
    bool isOpen = true;

    /// <summary>Selected text rather than text read off a screenshot: changes the card's wording and where it's sent.</summary>
    public bool ForSelectedText { get; init; }

    /// <summary>Added under the cloud's answer by the app itself (the scam check's advice), so it's always there.</summary>
    public string? AppendToAnswer { get; init; }

    /// <summary>"Show me where to click": what the user wants to do, and the names of the controls in their window.</summary>
    public bool ForGuide { get; init; }

    /// <summary>"Send what I found, names hidden": the private answers with placeholders, and what they stand for.</summary>
    public Assistant.Core.Understanding.Masked? Found { get; init; }

    public string QuestionLabel => ForGuide ? Ui.T("What you want to do", "Какво искаш да направиш") : ForSelectedText ? Ui.T("Your request", "Молбата ти") : Ui.T("Your question", "Въпросът ти");
    public string TextLabel => ForGuide ? Ui.T("Names of the buttons in that window", "Имената на бутоните в този прозорец") : Found is not null ? Ui.T("What I found, names hidden", "Какво намерих, със скрити имена")
                             : ForSelectedText ? Ui.T("Selected text", "Маркираният текст") : Ui.T("Text from your screen", "Текстът от екрана ти");

    public string Explanation => Found is not null
        ? Ui.T("Names, email addresses and phone numbers are replaced with [name 1], [email 1]…; the real ones stay here and are put back into the answer on this computer. Remove anything else private. Only your question and this text are sent (and logged in the sent folder).", "Имената, имейл адресите и телефоните са заменени с [name 1], [email 1]…; истинските остават тук и се връщат в отговора на този компютър. Махни всичко друго лично. Изпращат се само въпросът ти и този текст (и се записват в папката „sent“).")
        : ForGuide
        ? Ui.T("Only this and these names are sent (and logged in the sent folder), so cloud chat can pick where to click. Delete any line that's private, such as a file or a person's name.", "Изпращат се само това и тези имена (и се записват в папката „sent“), за да избере облачният чат къде да щракнеш. Изтрий всеки личен ред, например име на файл или на човек.")
        : ForSelectedText
        ? Ui.T("Only your request and this text are sent (and logged in the sent folder). Remove anything private first.", "Изпращат се само молбата ти и този текст (и се записват в папката „sent“). Първо махни всичко лично.")
        : Ui.T("Read off the screenshot on this computer. Fix anything it misread. Only your question and this text are sent (and logged in the sent folder); the screenshot stays here.", "Прочетено е от снимката на този компютър. Поправи, ако нещо е разчетено грешно. Изпращат се само въпросът ти и този текст (и се записват в папката „sent“); снимката остава тук.");

    public string Question
    {
        get => questionText;
        set => Set(ref questionText, value);
    }

    public string ScreenText
    {
        get => text;
        set => Set(ref text, value);
    }

    public bool IsOpen
    {
        get => isOpen;
        private set
        {
            Set(ref isOpen, value);
            OnChanged(nameof(ButtonsVisibility));
        }
    }

    public Visibility ButtonsVisibility => IsOpen ? Visibility.Visible : Visibility.Collapsed;

    public string Outcome
    {
        get => outcome;
        private set => Set(ref outcome, value);
    }

    public void Close(string result)
    {
        IsOpen = false;
        Outcome = result;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnChanged(name);
    }

    void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
