using System;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>Who may start which workout (spec 22, D14, R10).</summary>
public class WorkoutAccessTests
{
    private static readonly IWorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Later = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly WorkoutAccessPolicy Enforced = new(PlusRequired: true);
    private static readonly WorkoutAccessPolicy NotEnforced = new(PlusRequired: false);

    private static readonly AccessState Plus = new(true, AccessTier.Plus, AccessSource.Subscription, Later, true);
    private static readonly AccessState Base = new(true, AccessTier.Base, AccessSource.Subscription, Later, true);
    private static readonly AccessState BaseInGrace = new(true, AccessTier.Base, AccessSource.GracePeriod, Later, true);
    private static readonly AccessState BaseOnTrial = new(true, AccessTier.Base, AccessSource.Trial, Later, true);
    private static readonly AccessState Legacy = AccessState.LegacyUntil(Later);

    private static WorkoutDefinition Workout(string id) => Catalog.FindWorkout(id)!;

    [Fact]
    public void OnlyPlus_HasWorkouts()
    {
        Plus.HasWorkouts.Should().BeTrue();

        Base.HasWorkouts.Should().BeFalse();
        BaseOnTrial.HasWorkouts.Should().BeFalse("the trial opens the module through the guard, not through the tier");
        Legacy.HasWorkouts.Should().BeFalse("the free months of a 1.0 user are a promise about writing");
        AccessState.StoreUnavailable.HasWorkouts.Should().BeFalse();
        AccessState.ReadOnly.HasWorkouts.Should().BeFalse();
    }

    [Fact]
    public void TheRelease_AsksAboutTheTier()
    {
        // The workouts are what Plus sells (D14), and they reach the store with the Plus products
        // (owner, 2026-12-17). A build with this off hands the whole module to every Base
        // subscriber, and the next one would have to take it back: whoever turns it off must mean that.
        WorkoutAccessPolicy.Current.PlusRequired.Should().BeTrue();
    }

    [Fact]
    public void WhileTheTierIsNotAsked_EveryoneWhoMayWrite_StartsEverything()
    {
        foreach (var state in new[] { Plus, Base, BaseInGrace, BaseOnTrial, Legacy, AccessState.StoreUnavailable })
        {
            WorkoutAccess.Of(state, NotEnforced, trial: false).Should().Be(WorkoutStartAccess.Allowed, state.ToString());
            WorkoutAccess.Of(state, NotEnforced, trial: true).Should().Be(WorkoutStartAccess.Allowed, state.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadOnlyDiary_StartsNothing_NotEvenTheTrialWorkout(bool enforced)
    {
        var policy = new WorkoutAccessPolicy(enforced);

        WorkoutAccess.Of(AccessState.ReadOnly, policy, trial: true).Should().Be(WorkoutStartAccess.ReadOnly);
        WorkoutAccess.Of(AccessState.ReadOnly, policy, trial: false).Should().Be(WorkoutStartAccess.ReadOnly);
    }

    [Fact]
    public void Plus_StartsEverything()
    {
        WorkoutAccess.Of(Plus, Enforced, trial: false).Should().Be(WorkoutStartAccess.Allowed);
        WorkoutAccess.Of(Plus, Enforced, trial: true).Should().Be(WorkoutStartAccess.Allowed);
    }

    [Fact]
    public void BaseAndLegacy_StartTheTrialWorkoutOnly()
    {
        foreach (var state in new[] { Base, BaseInGrace, Legacy })
        {
            WorkoutAccess.Of(state, Enforced, trial: true).Should().Be(WorkoutStartAccess.Allowed, state.ToString());
            WorkoutAccess.Of(state, Enforced, trial: false).Should().Be(WorkoutStartAccess.NeedsPlus, state.ToString());
        }
    }

    [Fact]
    public void TheIntroductoryTrial_OpensEverything_WhateverWasSubscribedTo()
    {
        WorkoutAccess.Of(BaseOnTrial, Enforced, trial: false).Should().Be(WorkoutStartAccess.Allowed);
    }

    [Fact]
    public void WhereThereIsNoStore_NothingIsLocked()
    {
        // Android before Play Billing, Windows: there is nothing to buy, so there is nothing to lock.
        WorkoutAccess.Of(AccessState.StoreUnavailable, Enforced, trial: false).Should().Be(WorkoutStartAccess.Allowed);
    }

    [Fact]
    public void WhatOnlyPlusOpens_IsSaidOfAReadOnlyDiaryToo()
    {
        // The showcase offers a read-only diary Plus for such a thing: Base would not open it.
        WorkoutAccess.PlusOnly(AccessState.ReadOnly, Enforced, trial: false).Should().BeTrue();
        WorkoutAccess.PlusOnly(AccessState.ReadOnly, Enforced, trial: true).Should().BeFalse("Base is enough for the trial workout");
        WorkoutAccess.PlusOnly(AccessState.ReadOnly, NotEnforced, trial: false).Should().BeFalse();

        foreach (var state in new[] { Base, BaseInGrace, Legacy })
        {
            WorkoutAccess.PlusOnly(state, Enforced, trial: false).Should().BeTrue(state.ToString());
            WorkoutAccess.PlusOnly(state, Enforced, trial: true).Should().BeFalse(state.ToString());
            WorkoutAccess.PlusOnly(state, NotEnforced, trial: false).Should().BeFalse(state.ToString());
        }

        foreach (var state in new[] { Plus, BaseOnTrial, AccessState.StoreUnavailable })
        {
            WorkoutAccess.PlusOnly(state, Enforced, trial: false).Should().BeFalse(state.ToString());
        }
    }

    [Fact]
    public void TheMarksOfTheShowcase_FollowTheStateOfTheMoment()
    {
        var entitlements = new FixedEntitlementService(Base);
        var access = new WorkoutAccess(entitlements, Enforced);

        access.IsPlusNeeded.Should().BeTrue("the builder and the plans are Plus");
        access.IsPlusOnly(Workout("core-stability")).Should().BeTrue();
        access.IsPlusOnly(Workout("classic-circuit")).Should().BeFalse();

        entitlements.Set(Plus);
        access.IsPlusNeeded.Should().BeFalse();
        access.IsPlusOnly(Workout("core-stability")).Should().BeFalse();

        entitlements.Set(AccessState.ReadOnly);
        access.IsPlusNeeded.Should().BeTrue();
        access.IsPlusOnly(Workout("classic-circuit")).Should().BeFalse();
    }

    [Fact]
    public void OfTheCatalogue_BaseStartsTheClassicCircuit_AndNoOtherProgram()
    {
        var access = new WorkoutAccess(new FixedEntitlementService(Base), Enforced);

        var open = Catalog.Workouts.Where(w => access.CanStart(w) == WorkoutStartAccess.Allowed).Select(w => w.Id);

        open.Should().Equal("classic-circuit");
        Catalog.Workouts.Where(w => w.Id != "classic-circuit")
            .Should().OnlyContain(w => access.CanStart(w) == WorkoutStartAccess.NeedsPlus);
        access.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void ABuiltWorkout_IsNeverTheTrialOne()
    {
        var access = new WorkoutAccess(new FixedEntitlementService(Base), Enforced);
        var built = new CustomWorkout { Name = "Mine", Exercises = Workout("classic-circuit").Exercises.ToList() };

        access.CanStart(built.ToDefinition()).Should().Be(WorkoutStartAccess.NeedsPlus,
            "the same twelve exercises under the person's own name are a built workout, and the builder is Plus");
    }

    [Fact]
    public void TheGuard_AnswersFromTheStateOfTheMoment()
    {
        var entitlements = new FixedEntitlementService(Base);
        var access = new WorkoutAccess(entitlements, Enforced);
        var program = Workout("core-stability");

        access.CanStart(program).Should().Be(WorkoutStartAccess.NeedsPlus);

        entitlements.Set(Plus);
        access.CanStart(program).Should().Be(WorkoutStartAccess.Allowed);
        access.IsOpen.Should().BeTrue();

        entitlements.Set(AccessState.ReadOnly);
        access.CanStart(program).Should().Be(WorkoutStartAccess.ReadOnly);
        access.CanStart(Workout("classic-circuit")).Should().Be(WorkoutStartAccess.ReadOnly);
        access.IsOpen.Should().BeFalse();
    }
}
