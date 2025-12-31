// ManagerJob_GroupHunt.cs
// Copyright (c) 2024 Alexander Krivács Schrøder

using ColonyManagerRedux.Managers;
using jRW_GroupHunt;

namespace ColonyManagerRedux.GroupHunt.Core;

[HotSwappable]
internal sealed class ManagerJob_GroupHunt : ManagerJob<ManagerSettings_GroupHunt>
{
    public sealed class History : HistoryWorker<ManagerJob_GroupHunt>
    {
        public override Coroutine GetCountForHistoryChapterCoroutine(
            ManagerJob_GroupHunt managerJob,
            int tick,
            ManagerJobHistoryChapterDef chapterDef,
            Boxed<int> count
        )
        {
            var ticksBetweenOperations =
                ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(
                    (Func<
                        ManagerJob_GroupHunt,
                        int,
                        ManagerJobHistoryChapterDef,
                        Boxed<int>,
                        Coroutine
                    >)
                        GetCountForHistoryChapterCoroutine
                );

            if (chapterDef == ManagerJobHistoryChapterDefOf.CM_HistoryStock)
            {
                yield return managerJob
                    .TriggerThreshold.GetCurrentCountCoroutine(count)
                    .ResumeWhenOtherCoroutineIsCompleted();
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }
            else if (chapterDef == ManagerJobHistoryChapterDefOf.CM_HistoryDesignated)
            {
                var cachedValue = managerJob.GetYieldInTaggedCache();
                yield return cachedValue
                    .DoUpdateIfNeeded(force: true)
                    .ResumeWhenOtherCoroutineIsCompleted();
                yield return new ResumeAfterTicks(ticksBetweenOperations);
                count.Value = cachedValue.Value;
            }
            else if (chapterDef == ManagerJobHistoryChapterDefOf.CM_HistoryCorpses)
            {
                var cachedValue = managerJob.GetYieldInCorpsesCache();
                yield return cachedValue
                    .DoUpdateIfNeeded(force: true)
                    .ResumeWhenOtherCoroutineIsCompleted();
                yield return new ResumeAfterTicks(ticksBetweenOperations);
                count.Value = cachedValue.Value;
            }
            else
            {
                throw new ArgumentException($"Unexpected chapterDef value {chapterDef.defName}");
            }
        }

        public override Coroutine GetTargetForHistoryChapterCoroutine(
            ManagerJob_GroupHunt managerJob,
            int tick,
            ManagerJobHistoryChapterDef chapterDef,
            Boxed<int> target
        )
        {
            target.Value =
                chapterDef == ManagerJobHistoryChapterDefOf.CM_HistoryStock
                    ? managerJob.TriggerThreshold.TargetCount
                    : 0;
            yield break;
        }
    }

    public enum GroupHuntTargetResource
    {
        Leather,
        Meat,
    }

    private readonly MultiTickCachedValue<int> _corpseMeatCachedValue;
    private readonly MultiTickCachedValue<int> _corpseLeatherCachedValue;
    private readonly MultiTickCachedValue<int> _taggedMeatCachedValue;
    private readonly MultiTickCachedValue<int> _taggedLeatherCachedValue;

    private HashSet<PawnKindDef> _allowedAnimalsMeat = [];
    public HashSet<PawnKindDef> _allowedAnimalsLeather = [];

    public HashSet<PawnKindDef> AllowedAnimals =>
        TargetResource == GroupHuntTargetResource.Meat ? _allowedAnimalsMeat : _allowedAnimalsLeather;

    public Area? HuntingGrounds;

    public Utilities.SyncDirection Sync = Utilities.SyncDirection.AllowedToFilter;
    public bool SyncFilterAndAllowed = true;

    // Hunt triggering settings
    private const int TicksBetweenHuntChecks = 5000; // ~2 in-game hours
    private int _lastHuntCheckTick = -1;

    private bool _autoTriggerHunts = true;
    public ref bool AutoTriggerHunts => ref _autoTriggerHunts;
    private float _minAccuracyThreshold = 0.8f;
    public float MinAccuracyThreshold { get => _minAccuracyThreshold; set => _minAccuracyThreshold = Mathf.Clamp(value, 0.5f, 1f); }
    private float _minDaylightThreshold = 0.5f;
    public float MinDaylightThreshold { get => _minDaylightThreshold; set => _minDaylightThreshold = Mathf.Clamp(value, 0.2f, 0.8f); }

    private bool _unforbidCorpses = true;
    public ref bool UnforbidCorpses => ref _unforbidCorpses;
    private bool _unforbidAllCorpses = true;
    public ref bool UnforbidAllCorpses => ref _unforbidAllCorpses;

    private bool _animalsLockedToMap = ColonyManagerReduxMod.Settings.NewJobsShouldBeResourceLocked;
    public bool AnimalsLockedToMap
    {
        get => _animalsLockedToMap;
        set
        {
            if (_animalsLockedToMap != value)
            {
                _animalsLockedToMap = value;
                _allAnimals = null;
            }
        }
    }

    private List<PawnKindDef>? _allAnimals;
    public List<PawnKindDef> AllAnimals
    {
        get
        {
            _allAnimals ??=
            [
                .. Utilities_Hunting.GetMapPawnKindDefs(_animalsLockedToMap ? Manager.map : null),
            ];
            return _allAnimals;
        }
    }

    private GroupHuntTargetResource _targetResource = GroupHuntTargetResource.Meat;

    public Trigger_Threshold TriggerThreshold => (Trigger_Threshold)Trigger!;

    public ManagerJob_GroupHunt(Manager manager)
        : base(manager)
    {
        _corpseMeatCachedValue = new(0, GetMeatInCorpsesCoroutine);
        _corpseLeatherCachedValue = new(0, GetLeatherInCorpsesCoroutine);
        _taggedMeatCachedValue = new(0, GetMeatInTaggedCoroutine);
        _taggedLeatherCachedValue = new(0, GetLeatherInTaggedCoroutine);

        Trigger = new Trigger_Threshold(this)
        {
            AllowAnyThresholdChanged = ConfigureThresholdTriggerParentFilter,
        };

        TriggerThreshold.SettingsChanged = Notify_ThresholdFilterChanged;
    }

    public override void PostMake()
    {
        var settings = ManagerSettings;
        if (settings != null)
        {
            _targetResource = settings.DefaultTargetResource;
            ConfigureThresholdTriggerParentFilter();

            _unforbidCorpses = settings.DefaultUnforbidCorpses;
            _unforbidAllCorpses = settings.DefaultUnforbidAllCorpses;

            SyncFilterAndAllowed = settings.DefaultSyncFilterAndAllowed;

            foreach (var def in ManagerJob_Hunting.HumanLikeMeatDefs)
            {
                TriggerThreshold.ThresholdFilter.SetAllow(
                    def,
                    settings.DefaultAllowHumanLikeMeat
                );
            }

            TriggerThreshold.ThresholdFilter.SetAllow(
                ManagerThingDefOf.Meat_Megaspider,
                settings.DefaultAllowInsectMeat
            );

            if (ModsConfig.AnomalyActive)
            {
                TriggerThreshold.ThresholdFilter.SetAllow(
                    ManagerThingDefOf.Meat_Twisted,
                    settings.DefaultAllowTwistedMeat
                );
            }
        }
    }

    public override void PostImport()
    {
        base.PostImport();

        _ = _allowedAnimalsMeat.RemoveWhere(a => !AllAnimals.Contains(a));
        _ = _allowedAnimalsLeather.RemoveWhere(a => !AllAnimals.Contains(a));
    }

    public bool AllowAllHumanLikeMeat =>
        ManagerJob_Hunting.HumanLikeMeatDefs.All(TriggerThreshold.ThresholdFilter.Allows);
    public bool AllowNoneHumanLikeMeat =>
        !ManagerJob_Hunting.HumanLikeMeatDefs.Any(TriggerThreshold.ThresholdFilter.Allows);
    public bool AllowHumanLikeMeat
    {
        set
        {
            Sync = Utilities.SyncDirection.FilterToAllowed;
            foreach (var def in ManagerJob_Hunting.HumanLikeMeatDefs)
            {
                TriggerThreshold.ThresholdFilter.SetAllow(def, value);
            }
        }
    }

    public bool AllowInsectMeat
    {
        set
        {
            Sync = Utilities.SyncDirection.FilterToAllowed;
            TriggerThreshold.ThresholdFilter.SetAllow(ManagerThingDefOf.Meat_Megaspider, value);
        }
    }

    public bool AllowTwistedMeat
    {
        set
        {
            Sync = Utilities.SyncDirection.FilterToAllowed;
            TriggerThreshold.ThresholdFilter.SetAllow(ManagerThingDefOf.Meat_Twisted, value);
        }
    }

    public IEnumerable<Corpse> Corpses
    {
        get
        {
            var corpses = Manager
                .map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse)
                .ConvertAll(thing => (Corpse)thing);
            return corpses.Where(thing =>
                thing?.InnerPawn != null
                && (HuntingGrounds == null || HuntingGrounds.ActiveCells.Contains(thing.Position))
                && (_unforbidAllCorpses || AllowedAnimals.Contains(thing.InnerPawn.kindDef))
            );
        }
    }

    public GroupHuntTargetResource TargetResource
    {
        get => _targetResource;
        set
        {
            _targetResource = value;
            RefreshAllAnimals();
        }
    }

    public override bool IsValid => base.IsValid && TriggerThreshold != null;

    public override IEnumerable<string> Targets =>
        AllowedAnimals.Select(pk => pk.LabelCap.Resolve());

    public override WorkTypeDef? WorkTypeDef => DefDatabase<WorkTypeDef>.GetNamedSilentFail("jRW_GroupHunt_Work");

    public override void Tick()
    {
        base.Tick();

        if (!_autoTriggerHunts || !IsManaged || IsSuspended)
        {
            return;
        }

        var currentTick = Find.TickManager.TicksGame;
        if (_lastHuntCheckTick >= 0 &&
            currentTick - _lastHuntCheckTick < TicksBetweenHuntChecks)
        {
            return;
        }

        _lastHuntCheckTick = currentTick;

        if (HasTaggedAnimals())
        {
            TryTriggerHunt();
        }
    }

    public override void CleanUp(ManagerLog? jobLog = null)
    {
        // Remove all tags from animals we've tagged
        var tracker = GetGroupHuntTracker();
        if (tracker == null)
        {
            return;
        }

        var pawnsToUntag = GetTaggedAnimals()
            .Where(p => AllowedAnimals.Contains(p.kindDef))
            .ToList();

        foreach (var pawn in pawnsToUntag)
        {
            UntagAnimal(tracker, pawn, jobLog);
        }
    }

    public MultiTickCachedValue<int> GetYieldInCorpsesCache() =>
        TargetResource == GroupHuntTargetResource.Meat
            ? _corpseMeatCachedValue
            : _corpseLeatherCachedValue;

    public MultiTickCachedValue<int> GetYieldInTaggedCache() =>
        TargetResource == GroupHuntTargetResource.Meat
            ? _taggedMeatCachedValue
            : _taggedLeatherCachedValue;

    private Coroutine GetMeatInCorpsesCoroutine(AnyBoxed<int> count) =>
        GetResourceInCorpses(count, c => c.EstimatedMeatCount());

    private Coroutine GetLeatherInCorpsesCoroutine(AnyBoxed<int> count) =>
        GetResourceInCorpses(count, c => c.EstimatedLeatherCount());

    private Coroutine GetResourceInCorpses(AnyBoxed<int> count, Func<Corpse, int> resourceCounter)
    {
        var operationsPerTick = ColonyManagerReduxMod.Settings.GetOperationsPerTickForCoroutine(
            GetResourceInCorpses
        );
        var ticksBetweenOperations =
            ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(
                GetResourceInCorpses
            );

        foreach (var (corpse, i) in Corpses.Select((c, i) => (c, i)))
        {
            if (i > 0 && i % operationsPerTick == 0)
            {
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }

            if (
                IsCountedResource(corpse)
                && !corpse.IsForbidden(Faction.OfPlayer)
                && Manager.map.reachability.CanReachColony(corpse.Position)
            )
            {
                var slotGroup = Manager.map.haulDestinationManager.SlotGroupAt(corpse.Position);
                if (
                    slotGroup?.parent is Building_Storage building_Storage
                    && building_Storage.def == ThingDefOf.Grave
                )
                {
                    continue;
                }

                if (!corpse.IsNotFresh())
                {
                    count.Value += resourceCounter(corpse);
                }
            }
        }
    }

    private Coroutine GetMeatInTaggedCoroutine(AnyBoxed<int> count)
    {
        var operationsPerTick = ColonyManagerReduxMod.Settings.GetOperationsPerTickForCoroutine(
            GetMeatInTaggedCoroutine
        );
        var ticksBetweenOperations =
            ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(
                GetMeatInTaggedCoroutine
            );

        var taggedPawns = GetTaggedAnimals();
        var i = 0;
        foreach (var pawn in taggedPawns)
        {
            if (i > 0 && i % operationsPerTick == 0)
            {
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }

            if (pawn != null && AllowedAnimals.Contains(pawn.kindDef))
            {
                count.Value += pawn.EstimatedMeatCount();
            }
            i++;
        }
    }

    private Coroutine GetLeatherInTaggedCoroutine(AnyBoxed<int> count)
    {
        var operationsPerTick = ColonyManagerReduxMod.Settings.GetOperationsPerTickForCoroutine(
            GetLeatherInTaggedCoroutine
        );
        var ticksBetweenOperations =
            ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(
                GetLeatherInTaggedCoroutine
            );

        var taggedPawns = GetTaggedAnimals();
        var i = 0;
        foreach (var pawn in taggedPawns)
        {
            if (i > 0 && i % operationsPerTick == 0)
            {
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }

            if (pawn != null && AllowedAnimals.Contains(pawn.kindDef))
            {
                count.Value += pawn.EstimatedLeatherCount();
            }
            i++;
        }
    }

    private GroupHuntTracker? GetGroupHuntTracker()
    {
        return Current.Game?.GetComponent<GroupHuntTracker>();
    }

    private IEnumerable<Pawn> GetTaggedAnimals()
    {
        var tracker = GetGroupHuntTracker();
        if (tracker == null)
        {
            return [];
        }

        // Get all wild animals on the map and filter to those that are tagged
        return Manager.map.mapPawns.AllPawnsSpawned
            .Where(p =>
                p != null &&
                p.RaceProps.Animal &&
                p.Spawned &&
                p.Map == Manager.map &&
                !p.health.Dead &&
                tracker.IsGroupHuntTarget(p)
            );
    }

    private bool IsTaggedForGroupHunt(Pawn pawn)
    {
        var tracker = GetGroupHuntTracker();
        return tracker?.IsGroupHuntTarget(pawn) ?? false;
    }

    private void TagAnimal(GroupHuntTracker tracker, Pawn pawn, ManagerLog? jobLog = null)
    {
        if (!tracker.IsGroupHuntTarget(pawn))
        {
            tracker.ToggleGroupHunt(pawn, isAutoTag: false);
            jobLog?.AddDetail(
                "ColonyManagerRedux.GroupHunt.Logs.TaggedAnimal".Translate(pawn.LabelCap),
                pawn
            );
        }
    }

    private void UntagAnimal(GroupHuntTracker tracker, Pawn pawn, ManagerLog? jobLog = null)
    {
        if (tracker.IsGroupHuntTarget(pawn))
        {
            tracker.ToggleGroupHunt(pawn, isAutoTag: false);
            jobLog?.AddDetail(
                "ColonyManagerRedux.GroupHunt.Logs.UntaggedAnimal".Translate(pawn.LabelCap),
                pawn
            );
        }
    }

    public void RefreshAllAnimals()
    {
        _allAnimals = null;
        ConfigureThresholdTriggerParentFilter();
    }

    public void SetAnimalAllowed(PawnKindDef animal, bool allow, bool sync = true)
    {
        _ = allow ? AllowedAnimals.Add(animal) : AllowedAnimals.Remove(animal);

        if (SyncFilterAndAllowed && sync)
        {
            Sync = Utilities.SyncDirection.AllowedToFilter;

            ThingDef AnimalResource(PawnKindDef animal)
            {
                return TargetResource == GroupHuntTargetResource.Meat
                    ? animal.RaceProps.meatDef
                    : animal.RaceProps.leatherDef;
            }

            var resource = AnimalResource(animal);

            var setAllow = AllowedAnimals.Any(a => AnimalResource(a) == resource);
            TriggerThreshold.ThresholdFilter.SetAllow(resource, setAllow);
        }
    }

    public override Coroutine TryDoJobCoroutine(ManagerLog jobLog, Boxed<bool> workDone)
    {
        var tracker = GetGroupHuntTracker();
        if (tracker == null)
        {
            jobLog.AddDetail("ColonyManagerRedux.GroupHunt.Logs.NoMapComponent".Translate());
            yield break;
        }

        if (!TriggerThreshold.State)
        {
            if (JobState != ManagerJobState.Completed)
            {
                JobState = ManagerJobState.Completed;
                jobLog.AddDetail("ColonyManagerRedux.Logs.JobCompleted".Translate());

                CleanUp(jobLog);
            }
            yield break;
        }
        else
        {
            JobState = ManagerJobState.Active;
        }

        var operationsPerTick = ColonyManagerReduxMod.Settings.GetOperationsPerTickForCoroutine(
            TryDoJobCoroutine
        );
        var ticksBetweenOperations =
            ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(TryDoJobCoroutine);

        // Clean tags not in area
        CleanAreaTags(tracker, jobLog);
        yield return new ResumeAfterTicks(ticksBetweenOperations);

        // Calculate total count
        var corpsesCachedValue = GetYieldInCorpsesCache();
        yield return corpsesCachedValue
            .DoUpdateIfNeeded(force: true)
            .ResumeWhenOtherCoroutineIsCompleted();
        yield return new ResumeAfterTicks(ticksBetweenOperations);

        var taggedCachedValue = GetYieldInTaggedCache();
        yield return taggedCachedValue
            .DoUpdateIfNeeded(force: true)
            .ResumeWhenOtherCoroutineIsCompleted();
        yield return new ResumeAfterTicks(ticksBetweenOperations);

        Boxed<int> totalCount = new(
            TriggerThreshold.GetCurrentCount()
                + corpsesCachedValue.Value
                + taggedCachedValue.Value
        );

        // If over threshold, remove excess tags
        if (TriggerThreshold.DoesCountMeetTarget(totalCount))
        {
            var taggedPawns = GetTaggedAnimals()
                .Where(p => AllowedAnimals.Contains(p.kindDef))
                .OrderBy(p => p.EstimatedYield(TargetResource == GroupHuntTargetResource.Meat
                    ? ManagerJob_Hunting.HuntingTargetResource.Meat
                    : ManagerJob_Hunting.HuntingTargetResource.Leather))
                .ToList();

            foreach (var pawn in taggedPawns)
            {
                var yield = pawn.EstimatedYield(TargetResource == GroupHuntTargetResource.Meat
                    ? ManagerJob_Hunting.HuntingTargetResource.Meat
                    : ManagerJob_Hunting.HuntingTargetResource.Leather);
                totalCount.Value -= yield;
                if (TriggerThreshold.DoesCountMeetTarget(totalCount))
                {
                    UntagAnimal(tracker, pawn, jobLog);
                    workDone.Value = true;
                }
                else
                {
                    break;
                }
            }

            if (!workDone)
            {
                jobLog.AddDetail(
                    "ColonyManagerRedux.Logs.TargetsAlreadySatisfied".Translate(
                        "ColonyManagerRedux.Hunting.Logs.Animals".Translate(),
                        Def.label
                    )
                );
            }

            yield break;
        }

        jobLog.AddDetail(
            "ColonyManagerRedux.Logs.CurrentCount".Translate(
                totalCount.Value,
                TriggerThreshold.TargetCount
            )
        );

        // Unforbid corpses if allowed
        if (_unforbidCorpses)
        {
            yield return DoUnforbidCorpses(jobLog, workDone, totalCount)
                .ResumeWhenOtherCoroutineIsCompleted();
            yield return new ResumeAfterTicks(ticksBetweenOperations);

            if (workDone && TriggerThreshold.DoesCountMeetTarget(totalCount))
            {
                yield break;
            }
        }

        // Find and tag new animals
        List<Pawn> huntableAnimals = [];
        yield return GetTargetsSorted(
                huntableAnimals,
                IsValidUntaggedHuntingTarget,
                (p, d) => p.EstimatedYield(TargetResource == GroupHuntTargetResource.Meat
                    ? ManagerJob_Hunting.HuntingTargetResource.Meat
                    : ManagerJob_Hunting.HuntingTargetResource.Leather) / d
            )
            .ResumeWhenOtherCoroutineIsCompleted();
        yield return new ResumeAfterTicks(ticksBetweenOperations);

        if (huntableAnimals.Count == 0)
        {
            jobLog.AddDetail(
                "ColonyManagerRedux.Logs.NoValidTargets".Translate(
                    "ColonyManagerRedux.Hunting.Logs.Animals".Translate(),
                    Def.label
                )
            );
            yield break;
        }

        foreach (var (huntableAnimal, i) in huntableAnimals.Select((h, i) => (h, i)))
        {
            if (TriggerThreshold.DoesCountMeetTarget(totalCount))
            {
                break;
            }

            TagAnimal(tracker, huntableAnimal, jobLog);
            var yield = huntableAnimal.EstimatedYield(TargetResource == GroupHuntTargetResource.Meat
                ? ManagerJob_Hunting.HuntingTargetResource.Meat
                : ManagerJob_Hunting.HuntingTargetResource.Leather);
            totalCount.Value += yield;
            jobLog.AddDetail(
                "ColonyManagerRedux.GroupHunt.Logs.TaggedForHunt".Translate(
                    huntableAnimal.LabelCap,
                    yield,
                    totalCount.Value,
                    TriggerThreshold.TargetLabel
                ),
                huntableAnimal
            );
            workDone.Value = true;

            if (i > 0 && i % operationsPerTick == 0)
            {
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }
        }

        // Try to trigger a hunt if conditions are good
        if (_autoTriggerHunts && TryTriggerHunt())
        {
            jobLog.AddDetail("ColonyManagerRedux.GroupHunt.Logs.TriggeredHunt".Translate());
        }
    }

    private void CleanAreaTags(GroupHuntTracker tracker, ManagerLog jobLog)
    {
        if (HuntingGrounds == null)
        {
            return;
        }

        var outsideAreaCount = 0;
        var toRemove = GetTaggedAnimals()
            .Where(p => !HuntingGrounds.ActiveCells.Contains(p.Position))
            .ToList();

        foreach (var pawn in toRemove)
        {
            UntagAnimal(tracker, pawn);
            outsideAreaCount++;
        }

        if (outsideAreaCount > 0)
        {
            jobLog.AddDetail(
                "ColonyManagerRedux.GroupHunt.Logs.CleanedAreaTags".Translate(outsideAreaCount)
            );
        }
    }

    private Coroutine DoUnforbidCorpses(
        ManagerLog jobLog,
        Boxed<bool> workDone,
        Boxed<int> totalCount
    )
    {
        var operationsPerTick = ColonyManagerReduxMod.Settings.GetOperationsPerTickForCoroutine(
            DoUnforbidCorpses
        );
        var ticksBetweenOperations =
            ColonyManagerReduxMod.Settings.GetTicksBetweenOperationsForCoroutine(DoUnforbidCorpses);

        foreach (var (corpse, i) in Corpses.Select((c, i) => (c, i)))
        {
            if (TriggerThreshold.DoesCountMeetTarget(totalCount))
            {
                yield break;
            }

            if (corpse != null && !corpse.IsInAnyStorage() && corpse.IsForbidden(Faction.OfPlayer))
            {
                if (!corpse.IsNotFresh())
                {
                    corpse.SetForbidden(false, false);
                    workDone.Value = true;

                    var yield = corpse.EstimatedYield(TargetResource == GroupHuntTargetResource.Meat
                        ? ManagerJob_Hunting.HuntingTargetResource.Meat
                        : ManagerJob_Hunting.HuntingTargetResource.Leather);
                    totalCount.Value += yield;
                    jobLog.AddDetail(
                        "ColonyManagerRedux.Hunting.Logs.UnforbidCorpse".Translate(
                            corpse.Label,
                            yield,
                            totalCount.Value,
                            TriggerThreshold.TargetCount
                        ),
                        corpse
                    );
                }
            }

            if (i > 0 && i % operationsPerTick == 0)
            {
                yield return new ResumeAfterTicks(ticksBetweenOperations);
            }
        }
    }

    private bool IsValidUntaggedHuntingTarget(Pawn target) =>
        target.RaceProps.Animal
        && target.Map == Manager.map
        && !target.health.Dead
        && target.ageTracker.CurLifeStageIndex >= 2
        && AllowedAnimals.Contains(target.kindDef)
        && target.Spawned
        && !IsTaggedForGroupHunt(target)
        && Manager.map.designationManager.DesignationOn(target) == null
        && target.Faction == null
        && (HuntingGrounds == null || HuntingGrounds.ActiveCells.Contains(target.Position))
        && IsReachable(target, Verse.AI.PathEndMode.Touch);

    private bool IsCountedResource(PawnKindDef pawnKindDef)
    {
        var resourceDef =
            TargetResource == GroupHuntTargetResource.Meat
                ? pawnKindDef.RaceProps.meatDef
                : pawnKindDef.RaceProps.leatherDef;
        return resourceDef != null && TriggerThreshold.ThresholdFilter.Allows(resourceDef);
    }

    private bool IsValidResource(PawnKindDef pawnKindDef)
    {
        var resourceDef =
            TargetResource == GroupHuntTargetResource.Meat
                ? pawnKindDef.RaceProps.meatDef
                : pawnKindDef.RaceProps.leatherDef;
        return resourceDef != null;
    }

    private bool IsCountedResource(Pawn pawn) => IsCountedResource(pawn.kindDef);

    private bool IsCountedResource(Corpse corpse) => IsCountedResource(corpse.InnerPawn);

    private void ConfigureThresholdTriggerParentFilter()
    {
        if (!TriggerThreshold.AllowAnyThreshold)
        {
            TriggerThreshold.ParentFilter.SetDisallowAll();
            if (TargetResource == GroupHuntTargetResource.Meat)
            {
                foreach (
                    var item in Utilities_Hunting
                        .GetMapPawnKindDefs(Manager, false)
                        .Where(IsValidResource)
                )
                {
                    TriggerThreshold.ParentFilter.SetAllow(item.RaceProps.meatDef, true);
                }

                foreach (var meatDef in ManagerJob_Hunting.HumanLikeMeatDefs)
                {
                    TriggerThreshold.ParentFilter.SetAllow(meatDef, true);
                }

                TriggerThreshold.ParentFilter.SetAllow(ManagerThingDefOf.Meat_Megaspider, true);

                if (ModsConfig.AnomalyActive)
                {
                    TriggerThreshold.ParentFilter.SetAllow(ManagerThingDefOf.Meat_Twisted, true);
                }
            }
            else
            {
                foreach (
                    var item in Utilities_Hunting
                        .GetMapPawnKindDefs(Manager, false)
                        .Where(IsValidResource)
                )
                {
                    TriggerThreshold.ParentFilter.SetAllow(item.RaceProps.leatherDef, true);
                }
            }
        }
    }

    public void Notify_ThresholdFilterChanged()
    {
        ColonyManagerReduxMod.Instance.LogDebug("Threshold changed.");

        if (!SyncFilterAndAllowed || Sync == Utilities.SyncDirection.AllowedToFilter)
        {
            return;
        }

        foreach (var pawnKindDef in AllAnimals)
        {
            _ = IsCountedResource(pawnKindDef)
                ? AllowedAnimals.Add(pawnKindDef)
                : AllowedAnimals.Remove(pawnKindDef);
        }
    }

    protected override void Notify_AreaRemoved(Area area)
    {
        if (HuntingGrounds == area)
        {
            HuntingGrounds = null;
        }
    }

    public bool AreConditionsGoodForHunting()
    {
        if (!_autoTriggerHunts)
        {
            return false;
        }

        var map = Manager.map;

        // Check weather accuracy
        var weatherAccuracy = map.weatherManager.curWeather.accuracyMultiplier;
        if (weatherAccuracy < _minAccuracyThreshold)
        {
            return false;
        }

        // Check daylight
        var skyGlow = map.skyManager.CurSkyGlow;
        if (skyGlow < _minDaylightThreshold)
        {
            return false;
        }

        return true;
    }

    public bool TryTriggerHunt()
    {
        if (!AreConditionsGoodForHunting())
        {
            return false;
        }

        var tracker = GetGroupHuntTracker();
        if (tracker == null)
        {
            return false;
        }

        // Check if there are any tagged targets
        if (!tracker.HasAnyHuntTarget())
        {
            return false;
        }

        // Check if there's already an active hunt
        if (tracker.ActiveHunt != null)
        {
            return false;
        }

        // Find a Group Hunt building on the map by looking for buildings with the hunt gizmo
        // Only check buildings from the Group Hunt mod to avoid calling GetGizmos on unrelated buildings
        foreach (var building in Manager.map.listerBuildings.allBuildingsColonist)
        {
            // Filter to only Group Hunt mod buildings
            if (!building.def.defName.StartsWith("jRW_GroupHunt"))
            {
                continue;
            }

            try
            {
                var gizmos = building.GetGizmos();
                var huntGizmo = gizmos
                    .OfType<Command>()
                    .FirstOrDefault(g => g.tutorTag == "jRW_GroupHunt_HuntNext");

                if (huntGizmo != null && !huntGizmo.disabled)
                {
                    // Process the gizmo action
                    huntGizmo.ProcessInput(null);
                    return true;
                }
            }
            catch (Exception)
            {
                // Ignore errors from GetGizmos - other mods might cause issues
            }
        }

        return false;
    }

    public bool HasTaggedAnimals()
    {
        var tracker = GetGroupHuntTracker();
        return tracker?.HasAnyHuntTarget() ?? false;
    }

    private string? _tmpHuntingGroundsLabel;

    public override void ExposeData()
    {
        base.ExposeData();

        Scribe_Values.Look(ref _targetResource, "targetResource", GroupHuntTargetResource.Meat);
        Scribe_Collections.Look(ref _allowedAnimalsMeat, "allowedAnimals", LookMode.Def);
        Scribe_Collections.Look(ref _allowedAnimalsLeather, "allowedAnimalsLeather", LookMode.Def);
        Scribe_Values.Look(ref SyncFilterAndAllowed, "syncFilterAndAllowed", true);
        Scribe_Values.Look(ref _unforbidCorpses, "unforbidCorpses", true);
        Scribe_Values.Look(ref _unforbidAllCorpses, "unforbidAllCorpses", true);
        Scribe_Values.Look(
            ref _animalsLockedToMap,
            "animalsLockedToMap",
            ColonyManagerReduxMod.Settings.NewJobsShouldBeResourceLocked
        );
        Scribe_Values.Look(ref _autoTriggerHunts, "autoTriggerHunts", true);
        Scribe_Values.Look(ref _minAccuracyThreshold, "minAccuracyThreshold", 0.8f);
        Scribe_Values.Look(ref _minDaylightThreshold, "minDaylightThreshold", 0.5f);

        if (Manager.ScribeSameMapData)
        {
            Scribe_References.Look(ref HuntingGrounds, "huntingGrounds");
        }
        else
        {
            Utilities.Scribe_AreaByLabel(
                ref HuntingGrounds,
                ref _tmpHuntingGroundsLabel,
                "huntingGrounds",
                Manager.map.areaManager
            );
        }

        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            ConfigureThresholdTriggerParentFilter();
            TriggerThreshold.SettingsChanged = Notify_ThresholdFilterChanged;
            TriggerThreshold.AllowAnyThresholdChanged = ConfigureThresholdTriggerParentFilter;
        }
    }
}
