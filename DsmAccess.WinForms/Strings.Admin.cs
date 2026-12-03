namespace DsmAccess.WinForms;

/// <summary>Strings of "Administracja": shell, accounts, groups and permissions.</summary>
internal static partial class Strings
{
    public static string AdminTitle => T("Administracja NAS", "NAS administration");
    public static string AdminSectionLabel => T("&Sekcja:", "&Section:");
    public static string AdminSectionName => NameOf(AdminSectionLabel);
    public static string AdminSectionDescription => T("Tab przechodzi do zawartości sekcji.",
        "Tab moves into the section content.");
    public static string AdminNothingAvailable => T("Ten NAS nie udostępnia sekcji administracji.", "This NAS exposes no administration section.");
    public static string AdminCloseBusy => T("Trwa wysyłanie albo pobieranie aktualizacji DSM. Zamknięcie okna zatrzyma wysyłanie pliku i śledzenie pobierania; rozpoczęta instalacja trwa dalej. Zamknąć?",
        "A DSM update is being sent or downloaded. Closing the window stops sending the file and following the download; a started installation goes on. Close?");

    public static string AdminSecUsers => T("Konta użytkowników", "User accounts");
    public static string AdminSecGroups => T("Grupy i członkostwo", "Groups and membership");
    public static string AdminSecShares => T("Foldery udostępnione i uprawnienia", "Shared folders and permissions");
    public static string AdminSecFileServices => T("Usługi plików", "File services");
    public static string AdminSecLogs => T("Dzienniki systemowe", "System logs");
    public static string AdminSecBlock => T("Blokowanie adresów IP", "IP address blocking");
    public static string AdminSecUpdate => T("Aktualizacja DSM", "DSM update");

    public static string AdminLoadFailed(string reason) => T($"Nie udało się wczytać danych: {reason}", $"Could not load the data: {reason}");
    public static string AdminReasonWeakPassword => T("hasło nie spełnia reguł NAS-a", "the password does not meet the NAS rules");
    public static string AdminReasonInvalidName => T("nazwa jest nieprawidłowa lub już istnieje", "the name is invalid or already exists");
    public static string AdminReasonPermission => T("brak uprawnień", "permission denied");
    public static string AdminReasonUserTaken => T("konto o tej nazwie już istnieje", "an account with this name already exists");
    public static string AdminReasonGroupTaken => T("grupa o tej nazwie już istnieje", "a group with this name already exists");
    public static string AdminReasonShareTaken => T("folder udostępniony o tej nazwie już istnieje", "a shared folder with this name already exists");
    public static string AdminReasonShareLimit => T("osiągnięto maksymalną liczbę folderów udostępnionych", "the maximum number of shared folders has been reached");
    public static string AdminReasonWrongKey => T("klucz nie pasuje do tego folderu", "the key does not match this folder");

    // Type-the-name confirmation
    public static string AdminDelete => T("&Usuń", "&Delete");
    public static string AdminDeleteName => Plain(AdminDelete);
    public static string AdminDeleteWarningLabel => T("&Ostrzeżenie:", "&Warning:");
    public static string AdminDeleteWarningName => NameOf(AdminDeleteWarningLabel);
    public static string AdminDeleteRetypeLabel => T("Wpisz &ponownie nazwę, aby potwierdzić:", "Retype the &name to confirm:");
    public static string AdminDeleteRetypeName => NameOf(AdminDeleteRetypeLabel);
    public static string AdminDeleteMismatch => T("Wpisana nazwa różni się od nazwy usuwanego elementu.", "The typed name does not match the name of the item to delete.");

    // Users
    public static string UsersListLabel => T("&Użytkownicy:", "&Users:");
    public static string UsersListName => NameOf(UsersListLabel);
    public static string UsersListDescription => T("Delete usuwa użytkownika.", "Delete removes the user.");
    public static string UsersColName => T("Nazwa", "Name");
    public static string UsersColAccount => T("Konto", "Account");
    public static string UsersColStatus => T("Stan", "Status");
    public static string UsersColAdmin => T("Administrator", "Administrator");
    public static string UsersColEmail => T("Adres e-mail", "Email");
    public static string UsersColDescription => T("Opis", "Description");
    public static string UsersColGroups => T("Grupy", "Groups");
    public static string UsersActive => T("Aktywne", "Active");
    public static string UsersDisabled => T("Wyłączone", "Disabled");
    public static string UsersMembershipUnknown => T("nieznane", "unknown");
    public static string UsersCount(int n) => T($"Użytkownicy: {n}.", $"Users: {n}.");
    public static string UsersNew => T("&Nowy użytkownik…", "&New user…");
    public static string UsersNewName => NameOf(UsersNew);
    public static string UsersEdit => T("&Edytuj…", "&Edit…");
    public static string UsersEditName => NameOf(UsersEdit);
    public static string UsersDisable => T("Wyłącz &konto", "Disable &account");
    public static string UsersEnable => T("Włącz &konto", "Enable &account");
    public static string UsersDelete => T("&Usuń…", "&Delete…");
    public static string UsersDeleteName => NameOf(UsersDelete);
    public static string UsersPermissions => T("U&prawnienia…", "&Permissions…");
    public static string UsersPermissionsName => NameOf(UsersPermissions);

    public static string UsersCreateTitle => T("Nowy użytkownik", "Create user");
    public static string UsersFieldName => T("&Nazwa użytkownika:", "&User name:");
    public static string UsersFieldNameName => NameOf(UsersFieldName);
    public static string UsersFieldPassword => T("&Hasło:", "&Password:");
    public static string UsersFieldPasswordName => NameOf(UsersFieldPassword);
    public static string UsersFieldConfirm => T("&Potwierdź hasło:", "Con&firm password:");
    public static string UsersFieldConfirmName => NameOf(UsersFieldConfirm);
    public static string UsersFieldNewPassword => T("&Nowe hasło (puste = bez zmiany):", "&New password (empty = unchanged):");
    public static string UsersFieldNewPasswordName => NameOf(UsersFieldNewPassword);
    public static string UsersFieldEmail => T("Adres &e-mail (opcjonalnie):", "&Email address (optional):");
    public static string UsersFieldEmailName => NameOf(UsersFieldEmail);
    public static string UsersFieldDescription => T("&Opis (opcjonalnie):", "&Description (optional):");
    public static string UsersFieldDescriptionName => NameOf(UsersFieldDescription);
    public static string UsersFieldGroups => T("&Grupy użytkownika:", "Gr&oups of the user:");
    public static string UsersFieldGroupsName => NameOf(UsersFieldGroups);
    public static string UsersEveryoneNote => T("Każde konto należy do grupy users; NAS nie pozwala tego zmienić.", "Every account belongs to the users group; the NAS does not allow that to be changed.");
    public static string UsersRulesLabel => T("&Reguły haseł NAS-a:", "NAS password &rules:");
    public static string UsersRulesName => NameOf(UsersRulesLabel);
    public static string UsersRuleLength(int n) => T($"Co najmniej {n} znaków.", $"At least {n} characters.");
    public static string UsersRuleMixedCase => T("Wielkie i małe litery.", "Both uppercase and lowercase letters.");
    public static string UsersRuleDigit => T("Co najmniej jedna cyfra.", "At least one digit.");
    public static string UsersRuleSpecial => T("Co najmniej jeden znak specjalny.", "At least one special character.");
    public static string UsersRuleNoName => T("Bez nazwy konta i jego opisu.", "Neither the account name nor its description.");
    public static string UsersRuleNotCommon => T("Nie może być popularnym hasłem.", "Not a common password.");
    public static string UsersCreate => T("&Utwórz", "&Create");
    public static string UsersCreateName => Plain(UsersCreate);
    public static string UsersSave => T("&Zapisz", "&Save");
    public static string UsersSaveName => Plain(UsersSave);
    public static string UsersGenerate => T("Generuj ha&sło", "&Generate a password");
    public static string UsersGenerateName => Plain(UsersGenerate);
    public static string UsersCopyPassword => T("&Kopiuj hasło", "Cop&y password");
    public static string UsersCopyPasswordName => Plain(UsersCopyPassword);
    public static string UsersNeedName => T("Wpisz nazwę użytkownika.", "Enter the user name.");
    public static string UsersNeedPassword => T("Wpisz hasło.", "Enter the password.");
    public static string UsersPasswordMismatch => T("Hasła nie są takie same.", "The passwords do not match.");
    public static string UsersCreated(string name) => T($"Utworzono użytkownika {name}.", $"User created: {name}.");
    public static string UsersEditTitle(string name) => T($"Edycja użytkownika {name}", $"Edit user {name}");
    public static string UsersNoChanges => T("Brak zmian do zapisania.", "No changes to save.");
    public static string UsersUpdated(string name) => T($"Zapisano zmiany użytkownika {name}.", $"Saved the changes of user {name}.");
    public static string UsersWasDisabled(string name) => T($"Wyłączono konto {name}.", $"User disabled: {name}.");
    public static string UsersWasEnabled(string name) => T($"Włączono konto {name}.", $"User enabled: {name}.");
    public static string UsersDeleteTitle => T("Usunąć tego użytkownika?", "Delete this user?");
    public static string UsersDeleteWarning(string name) => T($"Konto „{name}” zostanie usunięte. Jego folder domowy może stać się niedostępny.", $"The “{name}” account will be deleted. Its home folder may become inaccessible.");
    public static string UsersWasDeleted(string name) => T($"Usunięto użytkownika {name}.", $"User deleted: {name}.");

    // Groups
    public static string GroupsListLabel => T("&Grupy:", "&Groups:");
    public static string GroupsListName => NameOf(GroupsListLabel);
    public static string GroupsListDescription => T("Delete usuwa grupę.", "Delete removes the group.");
    public static string GroupsColMembers => T("Członkowie", "Members");
    public static string GroupsCount(int n) => T($"Grupy: {n}.", $"Groups: {n}.");
    public static string GroupsMembersNotRead => T("nie odczytano", "not read");
    public static string GroupsMembersUnread(IReadOnlyList<string> groups, string reason) => T(
        $"Nie odczytano członków grup ({groups.Count}): {string.Join(", ", groups)}. {reason} Liczba członków jest nieznana.",
        $"The members of {groups.Count} groups were not read: {string.Join(", ", groups)}. {reason} Their member count is unknown.");
    public static string GroupsNew => T("&Nowa grupa…", "&New group…");
    public static string GroupsNewName => NameOf(GroupsNew);
    public static string GroupsMembers => T("&Członkowie…", "&Members…");
    public static string GroupsMembersName => NameOf(GroupsMembers);
    public static string GroupsPermissionsName => T("Uprawnienia", "Permissions");
    public static string GroupsDelete => T("&Usuń…", "&Delete…");
    public static string GroupsDeleteName => NameOf(GroupsDelete);
    public static string GroupsCreateTitle => T("Nowa grupa", "Create group");
    public static string GroupsFieldName => T("&Nazwa grupy:", "&Group name:");
    public static string GroupsFieldNameName => NameOf(GroupsFieldName);
    public static string GroupsNeedName => T("Wpisz nazwę grupy.", "Enter the group name.");
    public static string GroupsCreated(string name) => T($"Utworzono grupę {name}.", $"Group created: {name}.");
    public static string GroupsMembersTitle(string name) => T($"Członkowie grupy {name}", $"Members of group {name}");
    public static string GroupsMembersLabel => T("&Konta należące do grupy:", "&Accounts in the group:");
    public static string GroupsMembersListName => T("Konta należące do grupy", "Accounts in the group");
    public static string GroupsMembersSaved(string name, int joined, int left) => T($"Grupa {name}: dodano {joined}, usunięto {left}.", $"Group {name}: {joined} added, {left} removed.");
    public static string GroupsDeleteTitle => T("Usunąć tę grupę?", "Delete this group?");
    public static string GroupsDeleteWarning(string name) => T($"Grupa „{name}” zostanie usunięta razem z nadanymi przez nią uprawnieniami.", $"The “{name}” group will be deleted together with the permissions granted through it.");
    public static string GroupsWasDeleted(string name) => T($"Usunięto grupę {name}.", $"Group deleted: {name}.");

    // Permissions
    public static string PermTitleFolder(string share) => T($"Uprawnienia folderu {share}", $"Permissions of folder {share}");
    public static string PermTitleHolder(string holder) => T($"Uprawnienia konta {holder}", $"Permissions of {holder}");
    public static string PermListLabelFolder => T("&Konta i grupy:", "&Accounts and groups:");
    public static string PermListLabelHolder => T("&Foldery udostępnione:", "&Shared folders:");
    public static string PermListNameFolder => T("Konta i grupy", "Accounts and groups");
    public static string PermListNameHolder => T("Foldery udostępnione", "Shared folders");
    public static string PermColAccount => T("Konto lub grupa", "Account or group");
    public static string PermColFolder => T("Folder", "Folder");
    public static string PermColKind => T("Rodzaj", "Kind");
    public static string PermColOwn => T("Jawne prawo", "Explicit right");
    public static string PermColInherited => T("Prawo odziedziczone", "Inherited right");
    public static string PermKindUser => T("Użytkownik", "User");
    public static string PermKindGroup => T("Grupa", "Group");
    public static string PermLevelNone => T("Brak dostępu", "No access");
    public static string PermLevelReadWrite => T("Odczyt i zapis", "Read/write");
    public static string PermLevelReadOnly => T("Tylko odczyt", "Read only");
    public static string PermChangedSuffix => T(" (niezapisana zmiana)", " (unsaved change)");
    public static string PermDeny => T("&Brak dostępu", "&No access");
    public static string PermDenyName => Plain(PermDeny);
    public static string PermReadWrite => T("&Odczyt i zapis", "&Read/write");
    public static string PermReadWriteName => Plain(PermReadWrite);
    public static string PermReadOnly => T("&Tylko odczyt", "Read &only");
    public static string PermReadOnlyName => Plain(PermReadOnly);
    public static string PermDefault => T("&Domyślnie", "&Default");
    public static string PermDefaultName => Plain(PermDefault);
    public static string PermDefaultDescription => T("Zostaje tylko prawo odziedziczone z grup.", "Only the right inherited from groups remains.");
    public static string PermSave => T("&Zapisz", "&Save");
    public static string PermSaveName => Plain(PermSave);
    public static string PermDiscardConfirm => T("Odrzucić niezapisane zmiany uprawnień?", "Discard the unsaved permission changes?");
    public static string PermEmpty => T("Brak wierszy do wyświetlenia.", "Nothing to show.");
    public static string PermCount(int n) => T($"Wiersze: {n}.", $"Rows: {n}.");
    public static string PermSetLevel(int n, string level) => T($"Ustawiono „{level}” w wierszach: {n}. Zmiany wyśle Zapisz.", $"Set “{level}” on {n} rows. Save sends the changes.");
    public static string PermSetDefault(int n) => T($"Usunięto jawne prawo w wierszach: {n}. Zmiany wyśle Zapisz.", $"Cleared the explicit right on {n} rows. Save sends the changes.");
    public static string PermNoChanges => T("Brak zmian do zapisania.", "No changes to save.");
    public static string PermSaved(int n) => T($"Zapisano uprawnienia; zmienione wiersze: {n}.", $"Permissions saved; rows changed: {n}.");
}
