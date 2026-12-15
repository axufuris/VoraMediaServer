using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Analysis;

public class MarkerAssemblerTests
{
    private readonly MarkerAssembler _assembler = new();

    private static DetectedInterval Interval(double startSec, double endSec) => new()
    {
        Start = TimeSpan.FromSeconds(startSec),
        End = TimeSpan.FromSeconds(endSec)
    };

    [Fact]
    public void Returns_no_markers_when_duration_is_zero()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.Zero,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval>()
        });

        result.Should().BeEmpty();
    }

    [Fact]
    public void Returns_no_markers_when_silence_and_black_have_no_joint_gaps()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(30),
            // silence and black at non-overlapping ranges
            SilenceIntervals = new List<DetectedInterval> { Interval(10, 20) },
            BlackIntervals = new List<DetectedInterval> { Interval(100, 110) }
        });

        result.Should().BeEmpty();
    }

    [Fact]
    public void Detects_intro_from_a_joint_silence_black_gap_in_first_8_minutes()
    {
        // Joint gap at 30s-90s (silence + black overlap) → intro 0s..90s
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(45),
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 90) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 90) }
        });

        var intro = result.Single(m => m.Type == MarkerType.Intro);
        intro.Start.Should().Be(TimeSpan.Zero);
        intro.End.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public void Skips_intro_when_first_gap_is_outside_8_minute_window()
    {
        // First joint gap starts at 10 minutes — outside the 8-minute intro window
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(60),
            SilenceIntervals = new List<DetectedInterval> { Interval(600, 660) },
            BlackIntervals = new List<DetectedInterval> { Interval(600, 660) }
        });

        result.Where(m => m.Type == MarkerType.Intro).Should().BeEmpty();
    }

    [Fact]
    public void Detects_recap_before_intro_for_episodes()
    {
        // Episode with a "previously on" segment ending at ~40s and a theme/title
        // section ending at ~120s should produce TWO nested markers:
        //   Recap = 0..40s  ("Skip Recap" button)
        //   Intro = 0..120s ("Skip Intro" button covers both)
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(40),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 40), Interval(60, 120) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 40), Interval(60, 120) }
        });

        var recap = result.Single(m => m.Type == MarkerType.Recap);
        recap.Start.Should().Be(TimeSpan.Zero);
        recap.End.Should().Be(TimeSpan.FromSeconds(40));

        var intro = result.Single(m => m.Type == MarkerType.Intro);
        intro.Start.Should().Be(TimeSpan.Zero);
        intro.End.Should().Be(TimeSpan.FromSeconds(120));
    }

    [Fact]
    public void Single_gap_in_intro_window_produces_intro_but_no_recap()
    {
        // Only one joint gap (the title sequence break) — no recap to extract.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(40),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(60, 120) },
            BlackIntervals = new List<DetectedInterval> { Interval(60, 120) }
        });

        result.Single(m => m.Type == MarkerType.Intro).End.Should().Be(TimeSpan.FromSeconds(120));
        result.Where(m => m.Type == MarkerType.Recap).Should().BeEmpty();
    }

    [Fact]
    public void No_intro_or_recap_when_the_only_gaps_are_past_the_intro_cap()
    {
        // Gaps at 300s and 400s are both well past MaxIntroDuration (150s), so they
        // are mid-episode scene fades, not the opening. Neither an intro nor a recap
        // should be emitted — a 5-7 minute "intro" is the bug we're guarding against.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(40),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(300, 310), Interval(400, 410) },
            BlackIntervals = new List<DetectedInterval> { Interval(300, 310), Interval(400, 410) }
        });

        result.Where(m => m.Type == MarkerType.Recap).Should().BeEmpty();
        result.Where(m => m.Type == MarkerType.Intro).Should().BeEmpty();
    }

    [Fact]
    public void Intro_is_capped_and_ignores_a_later_mid_episode_scene_fade()
    {
        // Real opening ends at 95s; a scene fade at ~4 min also produces a joint gap.
        // The intro must land on the 95s gap, not balloon out to the 4-minute fade.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(45),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 95), Interval(240, 245) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 95), Interval(240, 245) }
        });

        result.Single(m => m.Type == MarkerType.Intro).End.Should().Be(TimeSpan.FromSeconds(95));
    }

    [Fact]
    public void Episode_gets_no_credits_when_the_only_late_gap_is_an_act_break()
    {
        // 30-min episode whose real credits roll (over music, no black) is invisible
        // to silence/black; the only gap past 60% is an act break at ~20 min leaving
        // a ~10-minute tail. Better to emit no credits than to mislabel 10 minutes.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(30),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(1200, 1205) },
            BlackIntervals = new List<DetectedInterval> { Interval(1200, 1205) }
        });

        result.Where(m => m.Type == MarkerType.Credits).Should().BeEmpty();
    }

    [Fact]
    public void Credits_over_black_are_detected_even_with_music_and_no_silence()
    {
        // House of the Dragon shape: ~54-min episode whose credits roll on a black
        // background from ~52:45 to the end, with the theme playing (no silence).
        // Detection must come from the BLACK frames alone — dense credit cards break
        // the black into pieces that merge back into one region.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(3233),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(3165, 3180), Interval(3186, 3205), Interval(3210, 3233)
            }
        });

        var credits = result.Single(m => m.Type == MarkerType.Credits);
        credits.Start.Should().Be(TimeSpan.FromSeconds(3165));
        credits.End.Should().Be(TimeSpan.FromSeconds(3233));
    }

    [Fact]
    public void Movies_do_not_get_recap_markers()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(120),
            IsEpisode = false,
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 40), Interval(60, 120) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 40), Interval(60, 120) }
        });

        result.Where(m => m.Type == MarkerType.Recap).Should().BeEmpty();
    }

    [Fact]
    public void Detects_credits_starting_in_the_last_40_percent_of_duration()
    {
        // 90-minute movie, credits gap at 80 minutes (≥ 60% threshold) → credits 80m..90m
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(90),
            SilenceIntervals = new List<DetectedInterval> { Interval(4800, 4860) },
            BlackIntervals = new List<DetectedInterval> { Interval(4800, 4860) }
        });

        var credits = result.Single(m => m.Type == MarkerType.Credits);
        credits.Start.Should().Be(TimeSpan.FromSeconds(4800));
        credits.End.Should().Be(TimeSpan.FromMinutes(90));
    }

    [Fact]
    public void Intro_is_suppressed_when_only_a_studio_logo_blip_is_found()
    {
        // A ~2s black+silence blip at 0:00 (an HBO/studio ident) is not a title
        // sequence — emitting a 0→2s intro just flashes a "Skip Intro" at the start.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(44),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(0, 2) },
            BlackIntervals = new List<DetectedInterval> { Interval(0, 2) }
        });

        result.Where(m => m.Type == MarkerType.Intro).Should().BeEmpty();
    }

    [Fact]
    public void Recap_is_suppressed_when_the_early_gap_is_too_short()
    {
        // A ~2s ident blip before the real title sequence shouldn't become a
        // "Skip Recap" — recaps are meaningful "previously on" segments.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(44),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(0, 2), Interval(60, 120) },
            BlackIntervals = new List<DetectedInterval> { Interval(0, 2), Interval(60, 120) }
        });

        result.Where(m => m.Type == MarkerType.Recap).Should().BeEmpty();
        result.Single(m => m.Type == MarkerType.Intro).End.Should().Be(TimeSpan.FromSeconds(120));
    }

    [Fact]
    public void Credits_extend_over_a_black_credits_roll_with_music()
    {
        // HBO-style credits (House of the Dragon): black roll with music, so the
        // only silence∩black gap is the final 1s fade. The credits start should
        // extend back over the whole black region, not sit at the last second.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(3938),  // 65:38
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(3937, 3938) },
            BlackIntervals = new List<DetectedInterval> { Interval(3809, 3938) }
        });

        var credits = result.Single(m => m.Type == MarkerType.Credits);
        credits.Start.Should().Be(TimeSpan.FromSeconds(3809));
        credits.End.Should().Be(TimeSpan.FromSeconds(3938));
    }

    [Fact]
    public void Credits_skips_a_late_act_break_and_lands_on_the_real_credits_roll()
    {
        // ~22.5-min episode (Batman: TAS shape): a commercial act break (~15:45)
        // and a scene fade (~17:34) both fall past the 60% mark, but the real
        // credits roll is the gap near the very end (~21:51). The old "first gap
        // past 60%" grabbed the act break and mislabeled 6 min of episode as
        // credits — auto-skipping real content and carving a bogus preview.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(1347),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>
            {
                Interval(30, 90),      // intro
                Interval(945, 950),    // act break ~15:45
                Interval(1054, 1058),  // scene fade ~17:34
                Interval(1311, 1315)   // real credits ~21:51
            },
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(30, 90),
                Interval(945, 950),
                Interval(1054, 1058),
                Interval(1311, 1315)
            }
        });

        var credits = result.Single(m => m.Type == MarkerType.Credits);
        credits.Start.Should().Be(TimeSpan.FromSeconds(1311));
        credits.End.Should().Be(TimeSpan.FromSeconds(1347));
        // No bogus mid-episode "preview" carved out of the act-break region.
        result.Where(m => m.Type == MarkerType.Preview).Should().BeEmpty();
    }

    [Fact]
    public void Credits_skips_a_late_act_break_on_a_longer_episode()
    {
        // ~44-min episode (The Orville shape): the last act break (~38:54) leaves a
        // ~5-min tail — only ~11% of runtime, so a fraction cap alone would still
        // grab it. The episode-length absolute cap lands on the real credits
        // (~43:17) instead.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(2637),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>
            {
                Interval(2334, 2338),  // act break ~38:54
                Interval(2597, 2601)   // real credits ~43:17
            },
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(2334, 2338),
                Interval(2597, 2601)
            }
        });

        var credits = result.Single(m => m.Type == MarkerType.Credits);
        credits.Start.Should().Be(TimeSpan.FromSeconds(2597));
        result.Where(m => m.Type == MarkerType.Preview).Should().BeEmpty();
    }

    [Fact]
    public void DetectCredits_false_suppresses_credits_but_keeps_intro()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(90),
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 90), Interval(4800, 4860) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 90), Interval(4800, 4860) },
            DetectCredits = false
        });

        result.Should().Contain(m => m.Type == MarkerType.Intro);
        result.Where(m => m.Type == MarkerType.Credits).Should().BeEmpty();
    }

    [Fact]
    public void DetectIntro_false_suppresses_intro_but_keeps_credits()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(90),
            SilenceIntervals = new List<DetectedInterval> { Interval(30, 90), Interval(4800, 4860) },
            BlackIntervals = new List<DetectedInterval> { Interval(30, 90), Interval(4800, 4860) },
            DetectIntro = false
        });

        result.Where(m => m.Type == MarkerType.Intro).Should().BeEmpty();
        result.Should().Contain(m => m.Type == MarkerType.Credits);
    }

    [Fact]
    public void Returned_markers_are_ordered_by_start_time()
    {
        // 45-min episode: recap, intro, credits. Markers should come out in time order.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(45),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>
            {
                Interval(30, 40),       // recap
                Interval(60, 120),      // intro
                Interval(2520, 2580)    // credits (~42 min, past 60% threshold of 27 min)
            },
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(30, 40),
                Interval(60, 120),
                Interval(2520, 2580)
            }
        });

        var starts = result.Select(m => m.Start.TotalSeconds).ToList();
        starts.Should().BeInAscendingOrder();
    }

    private static MarkerAssemblerInput CreditsWithGaps(double durationSec, bool mid, bool post, params double[] gapStarts) => new()
    {
        Duration = TimeSpan.FromSeconds(durationSec),
        IsEpisode = false,
        ExpectsMidCreditsStinger = mid,
        ExpectsPostCreditsStinger = post,
        SilenceIntervals = gapStarts.Select(s => Interval(s, s + 10)).ToList(),
        BlackIntervals = gapStarts.Select(s => Interval(s, s + 10)).ToList()
    };

    private List<(double Start, double End)> Scenes(MarkerAssemblerInput input) =>
        _assembler.Assemble(input)
            .Where(m => m.Type == MarkerType.CreditsScene)
            .OrderBy(m => m.Order)
            .Select(m => (m.Start.TotalSeconds, m.End.TotalSeconds))
            .ToList();

    [Fact]
    public void An_after_credits_scene_is_the_last_scene_in_the_credits()
    {
        Scenes(CreditsWithGaps(6000, mid: false, post: true, 4800, 5000, 5100))
            .Should().Equal((5010, 5100));
    }

    [Fact]
    public void A_mid_credits_scene_is_the_first_scene_in_the_credits()
    {
        Scenes(CreditsWithGaps(6000, mid: true, post: false, 4800, 5000, 5100))
            .Should().Equal((4810, 5000));
    }

    [Fact]
    public void A_movie_with_both_gets_the_first_and_the_last()
    {
        Scenes(CreditsWithGaps(6000, mid: true, post: true, 4800, 4900, 5000, 5100))
            .Should().Equal((4810, 4900), (5010, 5100));
    }

    [Fact]
    public void The_credits_crawl_between_two_gaps_is_not_taken_for_the_after_credits_scene()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(8700.6),
            IsEpisode = false,
            ExpectsPostCreditsStinger = true,
            SilenceIntervals = new List<DetectedInterval> { Interval(8128.5, 8133), Interval(8240, 8242.2), Interval(8659.2, 8662.5), Interval(8690.2, 8700.6) },
            BlackIntervals = new List<DetectedInterval> { Interval(8128.5, 8133.2), Interval(8239.9, 8246.5), Interval(8660.8, 8662.5), Interval(8688.8, 8700.6) }
        };

        Scenes(input).Should().Equal((8662.5, 8690.2));
    }

    [Fact]
    public void A_stretch_longer_than_five_minutes_is_never_a_scene()
    {
        Scenes(CreditsWithGaps(9000, mid: true, post: true, 7300, 7700))
            .Should().BeEmpty();
    }

    [Fact]
    public void A_stretch_covering_most_of_the_credits_is_never_a_scene()
    {
        Scenes(CreditsWithGaps(5600, mid: false, post: true, 5300, 5480))
            .Should().BeEmpty();
    }

    [Fact]
    public void Skips_credits_scenes_for_episodes_emits_preview_instead()
    {
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(45),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>
            {
                Interval(2520, 2530),  // credits start at 42 min
                Interval(2580, 2590),  // gap before preview
                Interval(2640, 2650)   // gap after preview
            },
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(2520, 2530),
                Interval(2580, 2590),
                Interval(2640, 2650)
            }
        });

        result.Where(m => m.Type == MarkerType.CreditsScene).Should().BeEmpty();
        var preview = result.SingleOrDefault(m => m.Type == MarkerType.Preview);
        preview.Should().NotBeNull();
    }

    [Fact]
    public void Stinger_count_is_capped_at_expected_count()
    {
        // ExpectsMidCreditsStinger=true + ExpectsPostCreditsStinger=true → up to 2 stingers
        // With 4 gaps in credits we'd have 3 possible inter-gap scenes; should only take first 2.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(120),
            IsEpisode = false,
            ExpectsMidCreditsStinger = true,
            ExpectsPostCreditsStinger = true,
            SilenceIntervals = new List<DetectedInterval>
            {
                Interval(4500, 4510),
                Interval(5000, 5010),
                Interval(5500, 5510),
                Interval(6000, 6010),
                Interval(6500, 6510)
            },
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(4500, 4510),
                Interval(5000, 5010),
                Interval(5500, 5510),
                Interval(6000, 6010),
                Interval(6500, 6510)
            }
        });

        var stingers = result.Where(m => m.Type == MarkerType.CreditsScene).ToList();
        stingers.Should().HaveCountLessThanOrEqualTo(2);
        stingers.Select(s => s.Order).Should().BeEquivalentTo(stingers.Select((_, i) => i + 1));
    }

    private enum Look
    {
        Scene,
        Crawl,
        Black,
        DarkGrey,
        BrightGrey,
        DarkColour,
        TintedText
    }

    private static List<PictureSample> Pictures(params (double From, double To, Look Look)[] spans) =>
        spans.SelectMany(span => Enumerable.Range((int)span.From, (int)(span.To - span.From)).Select(t => span.Look switch
        {
            Look.Crawl => Sample(t, saturation: 0.5, low: 16, mean: 26, peak: 230),
            Look.Black => Sample(t, saturation: 0, low: 16, mean: 16, peak: 20),
            Look.DarkGrey => Sample(t, saturation: 1.5, low: 16, mean: 35, peak: 200),
            Look.BrightGrey => Sample(t, saturation: 0.8, low: 16, mean: 80, peak: 235),
            Look.DarkColour => Sample(t, saturation: 6, low: 16, mean: 30, peak: 200),
            Look.TintedText => Sample(t, saturation: 1.6, low: 16, mean: 21, peak: 230),
            _ => Sample(t, saturation: 9, low: 20, mean: 70, peak: 220)
        })).ToList();

    private static PictureSample Sample(int second, double saturation, double low, double mean, double peak) => new()
    {
        Time = TimeSpan.FromSeconds(second),
        Saturation = saturation,
        LowLuma = low,
        MeanLuma = mean,
        PeakLuma = peak
    };

    private static MarkerAssemblerInput AntManShape(List<TimeSpan>? chapterStarts = null) => new()
    {
        Duration = TimeSpan.FromSeconds(7000),
        IsEpisode = false,
        ExpectsMidCreditsStinger = true,
        ExpectsPostCreditsStinger = true,
        SilenceIntervals = new List<DetectedInterval> { Interval(6000, 6003) },
        BlackIntervals = new List<DetectedInterval>
        {
            Interval(6000, 6003), Interval(6500, 6503), Interval(6530, 6531), Interval(6560, 6563),
            Interval(6620, 6650), Interval(6950, 6952), Interval(6990, 7000)
        },
        PictureSamples = Pictures((4200, 6620, Look.Scene), (6620, 6650, Look.Black), (6650, 6950, Look.Crawl),
            (6950, 6952, Look.Black), (6952, 6990, Look.Scene), (6990, 7000, Look.Black)),
        ChapterStarts = chapterStarts ?? new List<TimeSpan>()
    };

    private static double CreditsStart(List<DetectedMarker> markers) =>
        markers.Single(m => m.Type == MarkerType.Credits).Start.TotalSeconds;

    [Fact]
    public void Credits_start_at_the_titles_before_the_crawl_not_at_a_fade_late_in_the_movie()
    {
        var withoutPictures = AntManShape();
        withoutPictures.PictureSamples.Clear();

        CreditsStart(_assembler.Assemble(withoutPictures)).Should().Be(6000);
        CreditsStart(_assembler.Assemble(AntManShape())).Should().Be(6500);
    }

    [Fact]
    public void A_chapter_break_before_the_crawl_marks_where_the_titles_begin()
    {
        var input = AntManShape(new List<TimeSpan> { TimeSpan.FromSeconds(6490) });

        CreditsStart(_assembler.Assemble(input)).Should().Be(6490);
    }

    [Fact]
    public void A_brief_fade_in_the_last_scene_is_not_where_the_credits_start()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(10950),
            IsEpisode = false,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(10373, 10374.1), Interval(10483.7, 10521.7) },
            PictureSamples = Pictures((6600, 10483, Look.Scene), (10483, 10522, Look.Black), (10522, 10950, Look.Crawl))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(10483.7);
    }

    [Fact]
    public void A_scene_right_before_the_crawl_and_one_after_it_are_the_credits_scenes()
    {
        Scenes(AntManShape()).Should().Equal((6563, 6620), (6952, 6990));
    }

    [Fact]
    public void The_crawl_is_never_a_scene_and_a_scene_split_by_a_fade_stays_whole()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(6500),
            IsEpisode = false,
            ExpectsPostCreditsStinger = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval>
            {
                Interval(5500, 5510), Interval(6050, 6053), Interval(6150, 6170),
                Interval(6410, 6413), Interval(6440, 6444), Interval(6490, 6500)
            },
            PictureSamples = Pictures((3900, 6150, Look.Scene), (6150, 6170, Look.Black), (6170, 6410, Look.Crawl),
                (6410, 6413, Look.Black), (6413, 6490, Look.Scene), (6490, 6500, Look.Black))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(6050);
        Scenes(input).Should().Equal((6413, 6490));
    }

    private static MarkerAssemblerInput CrawlFrom6650(bool mid, bool post, List<DetectedInterval> black, params (double From, double To, Look Look)[] credits) => new()
    {
        Duration = TimeSpan.FromSeconds(7000),
        IsEpisode = false,
        ExpectsMidCreditsStinger = mid,
        ExpectsPostCreditsStinger = post,
        SilenceIntervals = new List<DetectedInterval>(),
        BlackIntervals = black,
        PictureSamples = Pictures(new[] { (4200d, 6620d, Look.Scene), (6620d, 6650d, Look.Black) }.Concat(credits).ToArray())
    };

    [Fact]
    public void A_mid_credits_scene_cut_straight_into_the_crawl_and_back_is_found()
    {
        var input = CrawlFrom6650(mid: true, post: false, [Interval(6620, 6650), Interval(6990, 7000)],
            (6650, 6800, Look.Crawl), (6800, 6860, Look.Scene), (6860, 6990, Look.Crawl), (6990, 7000, Look.Black));

        CreditsStart(_assembler.Assemble(input)).Should().Be(6620);
        Scenes(input).Should().Equal((6800, 6860));
    }

    [Fact]
    public void An_after_credits_scene_with_no_fade_before_it_runs_to_the_end()
    {
        var input = CrawlFrom6650(mid: false, post: true, [Interval(6620, 6650)],
            (6650, 6950, Look.Crawl), (6950, 7000, Look.Scene));

        Scenes(input).Should().Equal((6950, 7000));
    }

    [Fact]
    public void A_brief_dark_shot_inside_the_scene_keeps_it_whole()
    {
        var input = CrawlFrom6650(mid: true, post: false, [Interval(6620, 6650), Interval(6990, 7000)],
            (6650, 6800, Look.Crawl), (6800, 6830, Look.Scene), (6830, 6832, Look.Black), (6832, 6860, Look.Scene),
            (6860, 6990, Look.Crawl), (6990, 7000, Look.Black));

        Scenes(input).Should().Equal((6800, 6860));
    }

    [Fact]
    public void Coloured_logos_on_black_in_the_crawl_are_not_a_scene()
    {
        var input = CrawlFrom6650(mid: true, post: true, [Interval(6620, 6650), Interval(6990, 7000)],
            (6650, 6900, Look.Crawl), (6900, 6915, Look.DarkColour), (6915, 6990, Look.Crawl), (6990, 7000, Look.Black));

        Scenes(input).Should().BeEmpty();
    }

    [Fact]
    public void A_scene_in_the_crawl_is_left_alone_when_the_metadata_lists_none()
    {
        var input = CrawlFrom6650(mid: false, post: false, [Interval(6620, 6650), Interval(6990, 7000)],
            (6650, 6800, Look.Crawl), (6800, 6860, Look.Scene), (6860, 6990, Look.Crawl), (6990, 7000, Look.Black));

        Scenes(input).Should().BeEmpty();
    }

    [Fact]
    public void A_mid_credits_scene_cut_into_the_crawl_joins_an_after_credits_scene_set_off_by_black()
    {
        var input = CrawlFrom6650(mid: true, post: true, [Interval(6620, 6650), Interval(6940, 6945), Interval(6990, 7000)],
            (6650, 6750, Look.Crawl), (6750, 6800, Look.Scene), (6800, 6940, Look.Crawl), (6940, 6945, Look.Black),
            (6945, 6990, Look.Scene), (6990, 7000, Look.Black));

        Scenes(input).Should().Equal((6750, 6800), (6945, 6990));
    }

    [Fact]
    public void A_scene_before_the_crawl_with_nothing_setting_it_off_from_the_movie_is_left_alone()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(7000),
            IsEpisode = false,
            ExpectsMidCreditsStinger = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(6620, 6622), Interval(6990, 7000) },
            PictureSamples = Pictures((4200, 6620, Look.Scene), (6620, 6622, Look.Black), (6622, 6990, Look.Crawl), (6990, 7000, Look.Black))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(6620);
        Scenes(input).Should().BeEmpty();
    }

    [Fact]
    public void Describes_what_the_analyzer_saw_at_the_end_of_the_movie()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(112),
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(100, 103) },
            ChapterStarts = new List<TimeSpan> { TimeSpan.FromSeconds(105) },
            PictureSamples = Pictures((90, 100, Look.Scene), (100, 103, Look.Black), (103, 106, Look.Crawl), (106, 110, Look.Scene), (110, 112, Look.DarkColour))
        };

        MarkerAssembler.DescribeTail(input, TimeSpan.FromSeconds(100)).Should().Be(
            "pictures: 0:01:40 black 3s, 0:01:43 crawl 3s, 0:01:46 picture 4s, 0:01:50 dark 2s; black frames: 0:01:40-0:01:43; chapters: 0:01:45");
    }

    [Fact]
    public void Black_and_white_scenes_are_not_taken_for_the_crawl()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(6000),
            IsEpisode = false,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(5300, 5302), Interval(5700, 5702) },
            PictureSamples = Pictures((3600, 5300, Look.BrightGrey), (5302, 5700, Look.BrightGrey), (5702, 6000, Look.Crawl))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(5700);
    }

    [Fact]
    public void A_movie_that_already_looks_like_credits_falls_back_to_black_frames()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(6000),
            IsEpisode = false,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(4900, 4905) },
            PictureSamples = Pictures((3600, 5400, Look.DarkGrey), (5400, 6000, Look.Crawl))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(4900);
    }

    [Fact]
    public void A_dark_grey_scene_followed_by_more_movie_does_not_open_the_credits()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(6000),
            IsEpisode = false,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(5400, 5405) },
            PictureSamples = Pictures((3600, 4900, Look.Scene), (4900, 4960, Look.DarkGrey), (4960, 6000, Look.Scene))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(5400);
    }

    [Fact]
    public void Episode_credits_start_at_the_fade_into_the_crawl_not_at_an_act_break_before_it()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(2640),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(2400, 2405), Interval(2558, 2560) },
            PictureSamples = Pictures((1584, 2400, Look.Scene), (2400, 2405, Look.Black), (2405, 2558, Look.Scene),
                (2558, 2560, Look.Black), (2560, 2640, Look.Crawl))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(2558);
    }

    [Fact]
    public void Episode_credits_on_black_cards_start_at_the_fade()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(2640),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(2580, 2592), Interval(2600, 2612), Interval(2620, 2640) },
            PictureSamples = Pictures((1584, 2580, Look.Scene), (2580, 2592, Look.Black), (2592, 2600, Look.Crawl),
                (2600, 2612, Look.Black), (2612, 2620, Look.Crawl), (2620, 2640, Look.Black))
        };

        CreditsStart(_assembler.Assemble(input)).Should().Be(2580);
    }

    [Fact]
    public void Episode_credits_in_slightly_coloured_text_on_black_start_at_the_fade()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(2842),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(2098, 2101.4), Interval(2796.6, 2805.6), Interval(2840.6, 2842) },
            PictureSamples = Pictures((1705, 2098, Look.Scene), (2098, 2102, Look.Black), (2102, 2797, Look.Scene),
                (2797, 2806, Look.Black), (2806, 2833, Look.TintedText), (2833, 2841, Look.Scene), (2841, 2842, Look.Black))
        };

        CreditsStart(_assembler.Assemble(input)).Should().BeApproximately(2796.6, 0.001);
    }

    [Fact]
    public void An_act_break_in_a_sitcom_whose_credits_run_over_the_last_scene_is_not_the_credits()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(1300),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(1044.2, 1046), Interval(1298, 1300) },
            PictureSamples = Pictures((780, 1044, Look.Scene), (1044, 1046, Look.Black), (1046, 1298, Look.Scene),
                (1298, 1300, Look.Black))
        };

        _assembler.Assemble(input).Should().NotContain(m => m.Type == MarkerType.Credits);
    }

    [Fact]
    public void A_fade_into_a_night_scene_is_not_the_credits()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(2640),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(2450, 2452) },
            PictureSamples = Pictures((1584, 2450, Look.Scene), (2450, 2452, Look.Black), (2452, 2640, Look.DarkColour))
        };

        _assembler.Assemble(input).Should().NotContain(m => m.Type == MarkerType.Credits);
    }

    [Fact]
    public void The_last_seconds_of_black_at_the_end_of_an_episode_are_not_the_credits()
    {
        var input = new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromSeconds(1300),
            IsEpisode = true,
            SilenceIntervals = new List<DetectedInterval>(),
            BlackIntervals = new List<DetectedInterval> { Interval(1297, 1300) }
        };

        _assembler.Assemble(input).Should().NotContain(m => m.Type == MarkerType.Credits);
    }

    [Fact]
    public void Joint_gap_calculation_only_emits_overlap_of_silence_and_black()
    {
        // Silence: 10-30s. Black: 20-40s. Joint: 20-30s.
        var result = _assembler.Assemble(new MarkerAssemblerInput
        {
            Duration = TimeSpan.FromMinutes(20),
            SilenceIntervals = new List<DetectedInterval> { Interval(10, 30) },
            BlackIntervals = new List<DetectedInterval> { Interval(20, 40) }
        });

        // Joint gap is 20-30s — within the 8-minute intro window, so we get an intro marker
        // running from 0 to 30s (gap end).
        var intro = result.Single(m => m.Type == MarkerType.Intro);
        intro.End.Should().Be(TimeSpan.FromSeconds(30));
    }
}
