using FluentAssertions;
using NSubstitute;
using Vora.Application.Books.Scanning;
using Vora.Application.Settings;

namespace Vora.Application.Tests.Books;

public sealed class ReadingRulesHistoryTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 3, 1, 9, 30, 0, 123, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly Dictionary<string, string> _kept = [];
    private readonly ReadingRulesHistory _history;

    public ReadingRulesHistoryTests()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetPluginSettingAsync(ReadingRulesHistory.SettingsOwner, Arg.Any<string>()).Returns(call => _kept.GetValueOrDefault(call.ArgAt<string>(1)));
        settings.SetPluginSettingAsync(ReadingRulesHistory.SettingsOwner, Arg.Any<string>(), Arg.Any<string>()).Returns(call =>
        {
            _kept[call.ArgAt<string>(1)] = call.ArgAt<string>(2);
            return Task.CompletedTask;
        });
        _history = new ReadingRulesHistory(settings, _clock);
    }

    [Fact]
    public async Task Rules_count_from_the_first_start_that_has_them()
    {
        var first = _clock.Now.UtcDateTime;
        (await _history.InUseSinceAsync(new ReadingRules("comics", 1))).Should().Be(first);

        _clock.Now = _clock.Now.AddDays(5);
        var again = await _history.InUseSinceAsync(new ReadingRules("comics", 1));

        again.Should().Be(first);
        again.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public async Task New_rules_start_over_and_leave_other_files_alone()
    {
        var first = await _history.InUseSinceAsync(new ReadingRules("comics", 1));
        await _history.InUseSinceAsync(new ReadingRules("books", 1));
        _clock.Now = _clock.Now.AddDays(40);

        (await _history.InUseSinceAsync(new ReadingRules("comics", 2))).Should().Be(_clock.Now.UtcDateTime);
        (await _history.InUseSinceAsync(new ReadingRules("books", 1))).Should().Be(first);
    }

    [Fact]
    public async Task A_value_that_makes_no_sense_counts_as_new_rules()
    {
        _kept["comics"] = "1|yesterday";

        (await _history.InUseSinceAsync(new ReadingRules("comics", 1))).Should().Be(_clock.Now.UtcDateTime);
    }
}
