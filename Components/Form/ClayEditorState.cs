namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Снимок для проверки актуальности решения пользователя после ожидания.</summary>
public sealed record ClayEditorState(bool Modified, long Generation, long Revision, long? DraftRevision = null, long InputRevision = 0);
