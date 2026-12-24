namespace Orderly.Calendar;

public record Entry(string Id, string Title, string Start, string End, string Place, string Category);
public record Agenda(string Date, string Edition, Entry[] Items)
{
    public const string Tool = "calendar_agenda";
}
