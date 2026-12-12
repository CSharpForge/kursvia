using Kursvia.Core.Packages;

namespace Kursvia.Core.Tests.Packages;

/// <summary>UPL-006: a package version moves only along the allowed transitions; anything else throws.</summary>
public class PackageVersionStateTests
{
    private static readonly Guid PackageId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static PackageVersion NewUpload()
    {
        var v = PackageVersion.StartUpload(Guid.NewGuid(), PackageId, "course.zip", 10, 8 * 1024 * 1024, Now);
        v.RecordChunk(0, 10);
        return v;
    }

    public enum Move { Queue, StartProcessing, ReturnToQueue, Publish, Reject, Disable, Reenable }

    private static readonly Dictionary<PackageState, Move[]> Allowed = new()
    {
        [PackageState.Uploading] = [Move.Queue],
        [PackageState.Queued] = [Move.StartProcessing],
        [PackageState.Processing] = [Move.Publish, Move.Reject, Move.ReturnToQueue],
        [PackageState.Ready] = [Move.Disable],
        [PackageState.Rejected] = [],
        [PackageState.Disabled] = [Move.Reenable],
    };

    private static readonly Dictionary<Move, PackageState> Target = new()
    {
        [Move.Queue] = PackageState.Queued,
        [Move.StartProcessing] = PackageState.Processing,
        [Move.ReturnToQueue] = PackageState.Queued,
        [Move.Publish] = PackageState.Ready,
        [Move.Reject] = PackageState.Rejected,
        [Move.Disable] = PackageState.Disabled,
        [Move.Reenable] = PackageState.Ready,
    };

    private static PackageVersion In(PackageState state)
    {
        var v = NewUpload();
        var path = state switch
        {
            PackageState.Uploading => [],
            PackageState.Queued => new[] { Move.Queue },
            PackageState.Processing => [Move.Queue, Move.StartProcessing],
            PackageState.Ready => [Move.Queue, Move.StartProcessing, Move.Publish],
            PackageState.Rejected => [Move.Queue, Move.StartProcessing, Move.Reject],
            PackageState.Disabled => [Move.Queue, Move.StartProcessing, Move.Publish, Move.Disable],
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };
        foreach (var m in path)
        {
            Apply(v, m);
        }

        return v;
    }

    private static void Apply(PackageVersion v, Move move)
    {
        switch (move)
        {
            case Move.Queue: v.MarkQueued(Now); break;
            case Move.StartProcessing: v.StartProcessing(); break;
            case Move.ReturnToQueue: v.ReturnToQueue("ClamAV did not answer", Now.AddMinutes(1)); break;
            case Move.Publish: v.Publish(ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz"), ScormVersion.Scorm12, "index.html", 10, Now); break;
            case Move.Reject: v.Reject("media/intro.exe is a program file."); break;
            case Move.Disable: v.Disable("Abuse report"); break;
            case Move.Reenable: v.Reenable(); break;
        }
    }

    public static TheoryData<PackageState, Move> AllPairs()
    {
        var data = new TheoryData<PackageState, Move>();
        foreach (var s in Enum.GetValues<PackageState>())
        {
            foreach (var m in Enum.GetValues<Move>())
            {
                data.Add(s, m);
            }
        }

        return data;
    }

    [Fact]
    public void A_new_upload_starts_in_uploading()
    {
        var v = PackageVersion.StartUpload(Guid.NewGuid(), PackageId, "course.zip", 10, 8 * 1024 * 1024, Now);

        Assert.Equal(PackageState.Uploading, v.State);
        Assert.Equal(PackageId, v.PackageId);
        Assert.Null(v.Label);
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Only_the_allowed_transitions_succeed(PackageState from, Move move)
    {
        var v = In(from);

        if (Allowed[from].Contains(move))
        {
            Apply(v, move);
            Assert.Equal(Target[move], v.State);
        }
        else
        {
            Assert.Throws<InvalidPackageStateTransitionException>(() => Apply(v, move));
            Assert.Equal(from, v.State);
        }
    }

    [Fact]
    public void Publishing_records_the_label_and_the_scorm_version()
    {
        var v = In(PackageState.Processing);
        var label = ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz");

        v.Publish(label, ScormVersion.Scorm2004Edition4, "index.html", 1234, Now);

        Assert.Equal(label, v.Label);
        Assert.Equal(1234, v.ExtractedBytes);
        Assert.Equal("index.html", v.LaunchHref);
        Assert.Equal(ScormVersion.Scorm2004Edition4, v.ScormVersion);
    }

    [Fact]
    public void Rejecting_keeps_the_reason_for_the_owner()
    {
        var v = In(PackageState.Processing);

        v.Reject("media/intro.exe is a program file.");

        Assert.Equal("media/intro.exe is a program file.", v.StatusReason);
    }

    [Fact]
    public void Returning_to_the_queue_counts_the_attempts()
    {
        var v = In(PackageState.Processing);

        v.ReturnToQueue("ClamAV did not answer", Now.AddMinutes(1));
        v.StartProcessing();
        v.ReturnToQueue("ClamAV did not answer", Now.AddMinutes(5));

        Assert.Equal(2, v.ScanAttempts);
        Assert.Equal(PackageState.Queued, v.State);
        Assert.Equal(Now.AddMinutes(5), v.NextAttemptAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_rejection_needs_a_reason(string reason)
    {
        var v = In(PackageState.Processing);

        Assert.Throws<ArgumentException>(() => v.Reject(reason));
    }
}
