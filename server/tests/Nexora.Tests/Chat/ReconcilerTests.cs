using Nexora.Contracts;

namespace Nexora.Tests.Chat;

/// <summary>M10/M2: the reconciler makes Chat's event-fed read-model self-healing —
/// a lost `Unenrolled` (stale row) is removed and a lost `EnrollmentCreated`
/// (missing row) is added, using Learning's snapshot as truth.</summary>
public class ReconcilerTests(ChatApiFactory factory) : IClassFixture<ChatApiFactory>
{
    [Fact]
    public async Task Reconcile_removes_stale_rows_and_adds_missing_ones()
    {
        var educator = Guid.NewGuid();
        var stale = (User: Guid.NewGuid(), Course: Guid.NewGuid());   // in Chat, gone from Learning
        var missing = (User: Guid.NewGuid(), Course: Guid.NewGuid()); // in Learning, absent from Chat
        var intact = (User: Guid.NewGuid(), Course: Guid.NewGuid());  // in both

        await factory.EnrollAsync(stale.User, stale.Course, educator);   // simulate a lost Unenrolled
        await factory.EnrollAsync(intact.User, intact.Course, educator);

        // Learning's authoritative truth: intact + missing (NOT stale).
        var truth = new List<EnrollmentSnapshotItem>
        {
            new(intact.User, intact.Course, educator),
            new(missing.User, missing.Course, educator),
        };

        var (added, removed) = await factory.ReconcileAsync(truth);

        // Per-row outcomes are deterministic (unique ids); global counts aren't, since
        // the fixture DB is shared across tests in the class.
        Assert.True(added >= 1 && removed >= 1);
        Assert.False(await factory.HasProjectionAsync(stale.User, stale.Course));   // stale gone (M2)
        Assert.True(await factory.HasProjectionAsync(missing.User, missing.Course)); // missing added
        Assert.True(await factory.HasProjectionAsync(intact.User, intact.Course));   // intact kept
    }

    [Fact]
    public async Task An_empty_snapshot_never_wipes_the_projection()
    {
        // A Learning blip returning [] must NOT be read as "everyone unenrolled" —
        // deletes are skipped so we can't mass-revoke chat access on a transient error.
        var (user, course) = (Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(user, course, Guid.NewGuid());

        var (added, removed) = await factory.ReconcileAsync([]);

        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        Assert.True(await factory.HasProjectionAsync(user, course)); // survived the empty snapshot
    }

    [Fact]
    public async Task A_zero_educator_snapshot_row_never_overwrites_a_known_educator()
    {
        // Pre-M10 Learning rows migrate to EducatorId=Guid.Empty. The reconciler must
        // treat that as "member, educator unknown" — keep the row, DON'T zero Chat's
        // correct educator (which would break student↔educator authz).
        var (user, course, realEducator) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await factory.EnrollAsync(user, course, realEducator);

        await factory.ReconcileAsync([new(user, course, Guid.Empty)]);

        // A non-null real educator proves the row both survived (not deleted) and
        // wasn't zeroed. Global add/removed counts aren't asserted — the fixture DB
        // is shared, so other tests' rows perturb the totals (per-row is deterministic).
        Assert.Equal(realEducator, await factory.ProjectionEducatorAsync(user, course));
    }
}
