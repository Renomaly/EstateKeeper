#if QA_BUILD
using System.Text.Json;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>DalamudQA's commands to the QA build's own controls: each acts once, only where a click could, and never late.</summary>
public sealed class QaCommandTests
{
    private static readonly WidgetSeen Usable = new(Disabled: false, Visible: true, Covered: false);
    private readonly QaCommands commands;
    private long now;

    public QaCommandTests()
    {
        commands = new QaCommands(() => now);
        commands.SetBackground(true);
    }

    private CommandAnswer Offer(string id, bool field = false, WidgetSeen? seen = null) => commands.Offer(id, field, () => seen ?? Usable, out _);

    private (string? Status, string? Reason) Outcome()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(commands.Outcome));
        return (json.RootElement.GetProperty("status").GetString(), json.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public void Nothing_is_accepted_until_background_mode_is_on()
    {
        commands.SetBackground(false);
        Assert.Equal((0, "background mode is off"), commands.Queue("press", "run.start"));
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
    }

    [Fact]
    public void A_press_reaches_only_the_control_it_names_and_only_once()
    {
        var (seq, refused) = commands.Queue("press", "run.stop");
        Assert.Null(refused);
        Assert.Equal(1, seq);
        Assert.Equal("waiting", Outcome().Status);
        Assert.Equal(CommandAnswer.None, Offer("run.pause"));
        Assert.Equal(CommandAnswer.Act, Offer("run.stop"));
        Assert.Equal("done", Outcome().Status);
        Assert.Equal(CommandAnswer.None, Offer("run.stop"));
    }

    [Theory]
    [InlineData(true, true, false, "it's greyed out")]
    [InlineData(false, false, false, "it's scrolled out of view")]
    [InlineData(false, true, true, "a popup is open in front of it")]
    public void A_control_a_player_could_not_use_refuses(bool disabled, bool visible, bool covered, string reason)
    {
        commands.Queue("press", "run.start");
        Assert.Equal(CommandAnswer.None, Offer("run.start", seen: new WidgetSeen(disabled, visible, covered)));
        Assert.Equal(("refused", reason), Outcome());

        // It must be sent again: the refused press never fires when the control becomes usable.
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
    }

    [Fact]
    public void Text_only_goes_in_fields_and_presses_only_on_controls_that_are_pressed()
    {
        commands.Queue("text", "run.start", "3");
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
        Assert.Equal("refused", Outcome().Status);
        commands.Queue("press", "shopping.search");
        Assert.Equal(CommandAnswer.None, Offer("shopping.search", field: true));
        Assert.Equal("refused", Outcome().Status);

        commands.Queue("text", "shopping.search", "Hempen Camise", submit: true);
        Assert.Equal(CommandAnswer.Act, commands.Offer("shopping.search", true, () => Usable, out var command));
        Assert.Equal(("Hempen Camise", true), (command!.Text, command.Submit));
    }

    [Fact]
    public void Show_scrolls_to_a_control_that_is_out_of_view()
    {
        commands.Queue("show", "shopping.row.2997");
        Assert.Equal(CommandAnswer.Show, Offer("shopping.row.2997", seen: new WidgetSeen(false, false, false)));
        Assert.Equal("done", Outcome().Status);
    }

    [Fact]
    public void A_control_that_is_not_drawn_drops_the_command()
    {
        commands.Queue("press", "run.start");
        for (var i = 0; i <= QaCommands.MaxFrames; i++)
        {
            commands.BeginFrame();
        }

        Assert.Equal(("dropped", "the widget isn't on screen"), Outcome());
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
    }

    [Fact]
    public void A_command_never_acts_late_even_when_no_frames_were_drawn()
    {
        commands.Queue("press", "run.start");
        now += QaCommands.MaxAgeMs + 1;
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
        Assert.Equal("dropped", Outcome().Status);
    }

    [Fact]
    public void One_command_waits_at_a_time_and_turning_background_mode_off_drops_it()
    {
        commands.Queue("press", "run.start");
        Assert.Equal((0, "another command is waiting"), commands.Queue("press", "run.stop"));
        commands.SetBackground(false);
        Assert.Equal("dropped", Outcome().Status);
        commands.SetBackground(true);
        Assert.Equal(CommandAnswer.None, Offer("run.start"));
    }

    [Theory]
    [InlineData("click", "run.start", null)]
    [InlineData("press", "", null)]
    [InlineData("press", "run.start", "text")]
    [InlineData("text", "shopping.search", null)]
    public void Malformed_commands_are_refused(string op, string id, string? text)
    {
        var (seq, refused) = commands.Queue(op, id, text);
        Assert.Equal(0, seq);
        Assert.NotNull(refused);
        Assert.Equal("none", Outcome().Status);
    }

    [Fact]
    public void A_number_field_can_turn_letters_down()
    {
        commands.Queue("text", "shopping.quantity", "abc");
        commands.Offer("shopping.quantity", true, () => Usable, out var command);
        Assert.False(QaCommands.TryNumber(command!.Text, out _));
        commands.Reject(command, "it takes a whole number");
        Assert.Equal(("refused", "it takes a whole number"), Outcome());
        Assert.True(QaCommands.TryNumber("12", out var number));
        Assert.Equal(12, number);
    }

    [Fact]
    public void Requests_are_read_from_json()
    {
        var request = QaCommandRequest.Parse("""{"op":"window","id":"main","open":true,"width":560,"height":680}""");
        Assert.Equal(("window", "main", true, 560, 680), (request.Op, request.Id, request.Open, request.Width, request.Height));
        Assert.ThrowsAny<JsonException>(() => QaCommandRequest.Parse("nope"));
        Assert.ThrowsAny<JsonException>(() => QaCommandRequest.Parse("null"));
    }
}
#endif
