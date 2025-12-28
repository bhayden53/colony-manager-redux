// ManagerTab_GroupHunt.cs
// Copyright (c) 2024 Alexander Krivács Schrøder

using System.Text;
using ColonyManagerRedux.Managers;
using static ColonyManagerRedux.Constants;
using static ColonyManagerRedux.GroupHunt.Core.ManagerJob_GroupHunt;
using Resources = ColonyManagerRedux.Managers.Resources;

namespace ColonyManagerRedux.GroupHunt.Core;

[HotSwappable]
internal sealed class ManagerTab_GroupHunt(Manager manager) : ManagerTab<ManagerJob_GroupHunt>(manager)
{
    public ManagerJob_GroupHunt SelectedGroupHuntJob => SelectedJob!;

    private const string GroupHuntOptions = "GroupHunt.Options";

    protected override void DoMainContent(Rect rect)
    {
        Widgets.DrawMenuSection(rect);

        var optionsColumnRect = new Rect(
            rect.xMin,
            rect.yMin,
            rect.width * 3 / 5f,
            rect.height - Margin - ButtonSize.y
        );
        var animalsColumnRect = new Rect(
            optionsColumnRect.xMax,
            rect.yMin,
            rect.width * 2 / 5f,
            rect.height - Margin - ButtonSize.y
        );
        var buttonRect = new Rect(
            rect.xMax - ButtonSize.x,
            rect.yMax - ButtonSize.y,
            ButtonSize.x - Margin,
            ButtonSize.y - Margin
        );

        // Options column
        Widgets_Section.BeginSectionColumn(
            optionsColumnRect,
            GroupHuntOptions,
            out var position,
            out var width
        );
        DrawSection(
            GroupHuntOptions,
            "TargetResource",
            ref position,
            width,
            DrawTargetResource,
            "ColonyManagerRedux.Hunting.TargetResource".Translate()
        );
        DrawSection(
            GroupHuntOptions,
            "Threshold",
            ref position,
            width,
            DrawThresholdSettings,
            "ColonyManagerRedux.Threshold".Translate()
        );
        DrawSection(GroupHuntOptions, "UnforbidCorpses", ref position, width, DrawUnforbidCorpses);
        DrawSection(
            GroupHuntOptions,
            "HuntTrigger",
            ref position,
            width,
            DrawHuntTriggerSettings,
            "ColonyManagerRedux.GroupHunt.HuntTrigger".Translate()
        );
        DrawSection(
            GroupHuntOptions,
            "HuntingGrounds",
            ref position,
            width,
            DrawHuntingGrounds,
            "ColonyManagerRedux.Hunting.AreaRestriction".Translate()
        );
        Widgets_Section.EndSectionColumn(GroupHuntOptions, position);

        // Animals column
        Widgets_Section.BeginSectionColumn(
            animalsColumnRect,
            "GroupHunt.Animals",
            out position,
            out width
        );
        var refreshRect = new Rect(
            position.x + width - SmallIconSize - (2 * Margin),
            position.y + Margin,
            SmallIconSize,
            SmallIconSize
        );
        if (Widgets.ButtonImage(refreshRect, Resources.Refresh, Color.grey))
        {
            SelectedGroupHuntJob.RefreshAllAnimals();
        }

        var padlockRect = new Rect(
            refreshRect.x - (SmallIconSize + 1) - (2 * Margin),
            position.y + Margin,
            SmallIconSize + 1,
            SmallIconSize
        );
        if (
            Widgets.ButtonImage(
                padlockRect,
                SelectedGroupHuntJob.AnimalsLockedToMap
                    ? Resources.PadlockClosed
                    : Resources.PadlockOpen,
                Color.grey
            )
        )
        {
            SelectedGroupHuntJob.AnimalsLockedToMap = !SelectedGroupHuntJob.AnimalsLockedToMap;
        }

        Widgets_Section.Section(
            ref position,
            width,
            DrawAnimalShortcuts,
            "ColonyManagerRedux.Hunting.Animals".Translate()
        );
        Widgets_Section.Section(ref position, width, DrawAnimalList);
        Widgets_Section.EndSectionColumn("GroupHunt.Animals", position);

        // Manage/Delete button
        if (!SelectedGroupHuntJob.IsManaged)
        {
            if (Widgets.ButtonText(buttonRect, "ColonyManagerRedux.Common.Manage".Translate()))
            {
                SelectedGroupHuntJob.IsManaged = true;
                Manager.JobTracker.Add(SelectedGroupHuntJob);
                Refresh();
            }
        }
        else
        {
            if (Widgets.ButtonText(buttonRect, "ColonyManagerRedux.Common.Delete".Translate()))
            {
                Manager.JobTracker.Delete(SelectedGroupHuntJob);
                Selected = MakeNewJob();
                Refresh();
            }
        }
    }

    public float DrawAnimalList(Vector2 pos, float width)
    {
        var start = pos;
        var allowedAnimals = SelectedGroupHuntJob.AllowedAnimals;
        var allAnimals = SelectedGroupHuntJob.AllAnimals;

        var rowRect = new Rect(pos.x, pos.y, width, ListEntryHeight);
        foreach (var animalDef in allAnimals)
        {
            var toggleRect = rowRect;

            if (ColonyManagerReduxMod.Settings.ShowInfoCardButtonsWherePossible)
            {
                var infoRect = new Rect(
                    rowRect.xMin,
                    rowRect.yMin + ((ListEntryHeight - SmallIconSize) / 2) - 2,
                    SmallIconSize,
                    SmallIconSize
                );
                _ = Widgets.InfoCardButton(infoRect, animalDef.race);

                toggleRect.xMin += SmallIconSize;
            }

            Utilities.DrawToggle(
                toggleRect,
                animalDef.LabelCap,
                new TipSignal(
                    GetAnimalKindTooltip(animalDef, SelectedGroupHuntJob.TargetResource),
                    animalDef.GetHashCode()
                ),
                allowedAnimals.Contains(animalDef),
                () =>
                    SelectedGroupHuntJob.SetAnimalAllowed(
                        animalDef,
                        !allowedAnimals.Contains(animalDef)
                    )
            );

            var iconRect = new Rect(
                toggleRect.xMax - (2 * (SmallIconSize + Margin)) - Margin,
                toggleRect.yMin + ((toggleRect.height - SmallIconSize) / 2),
                SmallIconSize,
                SmallIconSize
            );

            // Aggressive animal warning
            if (animalDef.RaceProps.manhunterOnDamageChance >= 0.1)
            {
                var color = GUI.color;
                GUI.color = allowedAnimals.Contains(animalDef)
                    ? animalDef.RaceProps.manhunterOnDamageChance > 0.25
                        ? Color.red
                        : Resources.Orange
                    : Color.gray;
                GUI.DrawTexture(iconRect, Resources.ClawIcon);
                GUI.color = color;

                iconRect.x -= Margin + SmallIconSize;
            }

            // Venerated animal warning
            if (ModsConfig.IdeologyActive)
            {
                var atLeastOneVenerated = false;
                var allVenerated = true;
                foreach (var item in Manager.map.mapPawns.FreeColonistsSpawned)
                {
                    var isVenerated =
                        item.Ideo != null && item.Ideo.IsVeneratedAnimal(animalDef.race);
                    atLeastOneVenerated |= isVenerated;
                    allVenerated &= isVenerated;
                }

                if (atLeastOneVenerated)
                {
                    var color = GUI.color;
                    GUI.color = allowedAnimals.Contains(animalDef)
                        ? allVenerated
                            ? Color.red
                            : Resources.Orange
                        : Color.gray;
                    GUI.DrawTexture(iconRect, Resources.Venerated);
                    GUI.color = color;

                    TooltipHandler.TipRegion(
                        iconRect,
                        "ColonyManagerRedux.Hunting.VeneratedAnimal.Tip".Translate(
                            allVenerated
                                ? "ColonyManagerRedux.Misc.All".Translate()
                                : "ColonyManagerRedux.Misc.Some".Translate()
                        )
                    );

                    iconRect.x -= Margin + SmallIconSize;
                }
            }

            rowRect.y += ListEntryHeight;
        }

        return rowRect.yMin - start.y;
    }

    public static string GetAnimalKindTooltip(
        PawnKindDef kind,
        GroupHuntTargetResource targetResource
    )
    {
        var sb = new StringBuilder();
        _ = sb.Append(kind.race.description);

        if (kind?.race?.race != null)
        {
            _ = sb.Append("\n\n");

            var resourceDef =
                targetResource == GroupHuntTargetResource.Meat
                    ? kind.race.race.meatDef
                    : kind.race.race.leatherDef;
            if (resourceDef != null)
            {
                var yield = targetResource == GroupHuntTargetResource.Meat
                    ? kind.EstimatedMeatCount()
                    : kind.EstimatedLeatherCount();
                _ = sb.AppendLine(I18n.YieldOne($"{yield}x {resourceDef.label}"));
                _ = sb.AppendLine();
            }

            _ = sb.Append(I18n.Aggressiveness(kind.race.race.manhunterOnDamageChance));
        }

        return sb.ToString();
    }

    private readonly List<PawnKindDef> _tmpPawnKinds = [];

    public float DrawAnimalShortcuts(Vector2 pos, float width)
    {
        using var _ = new DoOnDispose(_tmpPawnKinds.Clear);

        var start = pos;

        var allowedAnimals = SelectedGroupHuntJob.AllowedAnimals;
        var allAnimals = SelectedGroupHuntJob.AllAnimals;

        // Toggle all
        var rowRect = new Rect(pos.x, pos.y, width, ListEntryHeight);
        DrawShortcutToggle(
            allAnimals,
            allowedAnimals,
            (a, v) => SelectedGroupHuntJob.SetAnimalAllowed(a, v),
            rowRect,
            "ColonyManagerRedux.Shortcuts.All",
            null
        );

        // Toggle predators
        rowRect.y += ListEntryHeight;
        _tmpPawnKinds.Clear();
        _tmpPawnKinds.AddRange(allAnimals.Where(a => a.RaceProps.predator));
        DrawShortcutToggle(
            _tmpPawnKinds,
            allowedAnimals,
            (a, v) => SelectedGroupHuntJob.SetAnimalAllowed(a, v),
            rowRect,
            "ColonyManagerRedux.Hunting.Predators",
            "ColonyManagerRedux.Hunting.Predators.Tip"
        );

        // Aggressive animals
        rowRect.y += ListEntryHeight;
        _tmpPawnKinds.Clear();
        _tmpPawnKinds.AddRange(allAnimals.Where(a => a.RaceProps.manhunterOnDamageChance >= 0.05));
        DrawShortcutToggle(
            _tmpPawnKinds,
            allowedAnimals,
            (a, v) => SelectedGroupHuntJob.SetAnimalAllowed(a, v),
            rowRect,
            "ColonyManagerRedux.Hunting.Aggressive",
            "ColonyManagerRedux.Hunting.Aggressive.Tip"
        );

        // Herd animals
        rowRect.y += ListEntryHeight;
        _tmpPawnKinds.Clear();
        _tmpPawnKinds.AddRange(allAnimals.Where(a => a.RaceProps.herdAnimal));
        DrawShortcutToggle(
            _tmpPawnKinds,
            allowedAnimals,
            (a, v) => SelectedGroupHuntJob.SetAnimalAllowed(a, v),
            rowRect,
            "ColonyManagerRedux.Hunting.HerdAnimals",
            "ColonyManagerRedux.Hunting.HerdAnimals.Tip"
        );

        // Exploding animals
        _tmpPawnKinds.Clear();
        _tmpPawnKinds.AddRange(
            allAnimals.Where(a =>
                a.RaceProps.deathAction.workerClass == typeof(DeathActionWorker_SmallExplosion)
                || a.RaceProps.deathAction.workerClass == typeof(DeathActionWorker_BigExplosion)
            )
        );

        if (_tmpPawnKinds.Count > 0)
        {
            rowRect.y += ListEntryHeight;
            DrawShortcutToggle(
                _tmpPawnKinds,
                allowedAnimals,
                (a, v) => SelectedGroupHuntJob.SetAnimalAllowed(a, v),
                rowRect,
                "ColonyManagerRedux.Hunting.Exploding",
                "ColonyManagerRedux.Hunting.Exploding.Tip"
            );
        }

        return rowRect.yMax - start.y;
    }

    public float DrawHuntingGrounds(ManagerJob_GroupHunt job, Vector2 pos, float width)
    {
        var start = pos;
        AreaAllowedGUI.DoAllowedAreaSelectors(ref pos, width, ref job.HuntingGrounds, 5, Manager);
        return pos.y - start.y;
    }

    public float DrawTargetResource(ManagerJob_GroupHunt job, Vector2 pos, float width)
    {
        var targetResource = (GroupHuntTargetResource[])Enum.GetValues(typeof(GroupHuntTargetResource));

        var cellWidth = width / targetResource.Length;

        var cellRect = new Rect(pos.x, pos.y, cellWidth, ListEntryHeight);

        foreach (var type in targetResource)
        {
            Utilities.DrawToggle(
                cellRect,
                $"ColonyManagerRedux.Hunting.TargetResource.{type}".Translate(),
                $"ColonyManagerRedux.Hunting.TargetResource.{type}.Tip".Translate(),
                job.TargetResource == type,
                () => job.TargetResource = type,
                () => { },
                wrap: false
            );
            cellRect.x += cellWidth;
        }

        return ListEntryHeight;
    }

    public float DrawThresholdSettings(ManagerJob_GroupHunt job, Vector2 pos, float width)
    {
        var start = pos;

        var currentCount = job.TriggerThreshold.GetCurrentCount();
        var corpsesCache = job.GetYieldInCorpsesCache();
        _ = corpsesCache.DoUpdateIfNeeded();
        var corpseCount = corpsesCache.Value;
        var taggedCache = job.GetYieldInTaggedCache();
        _ = taggedCache.DoUpdateIfNeeded();
        var taggedCount = taggedCache.Value;
        var targetLabel = job.TriggerThreshold.TargetLabel;

        job.TriggerThreshold.DrawTriggerConfig(
            ref pos,
            width,
            ListEntryHeight,
            "ColonyManagerRedux.GroupHunt.TargetCount".Translate(
                currentCount,
                corpseCount,
                taggedCount,
                targetLabel
            ),
            "ColonyManagerRedux.GroupHunt.TargetCountTooltip".Translate(
                currentCount,
                corpseCount,
                taggedCount,
                targetLabel
            ),
            [],  // Group Hunt uses tags, not designations
            delegate
            {
                job.Sync = Utilities.SyncDirection.FilterToAllowed;
            },
            null
        );

        Utilities.DrawToggle(
            ref pos,
            width,
            "ColonyManagerRedux.SyncFilterAndAllowed".Translate(),
            "ColonyManagerRedux.Hunting.SyncFilterAndAllowed.Tip".Translate(),
            ref job.SyncFilterAndAllowed
        );

        Utilities.DrawToggle(
            ref pos,
            width,
            "ColonyManagerRedux.Threshold.PathBasedDistance".Translate(),
            "ColonyManagerRedux.Threshold.PathBasedDistance.Tip".Translate(),
            ref job.UsePathBasedDistance,
            true
        );
        Utilities.DrawReachabilityToggle(ref pos, width, ref job.ShouldCheckReachable);

        if (job.TargetResource == GroupHuntTargetResource.Meat)
        {
            Utilities.DrawToggle(
                ref pos,
                width,
                "ColonyManagerRedux.Hunting.AllowHumanMeat".Translate(),
                "ColonyManagerRedux.Hunting.AllowHumanMeat.Tip".Translate(),
                job.AllowAllHumanLikeMeat,
                job.AllowNoneHumanLikeMeat,
                () => job.AllowHumanLikeMeat = true,
                () => job.AllowHumanLikeMeat = false
            );

            Utilities.DrawToggle(
                ref pos,
                width,
                "ColonyManagerRedux.Hunting.AllowInsectMeat".Translate(),
                "ColonyManagerRedux.Hunting.AllowInsectMeat.Tip".Translate(),
                job.TriggerThreshold.ThresholdFilter.Allows(ManagerThingDefOf.Meat_Megaspider),
                () => job.AllowInsectMeat = true,
                () => job.AllowInsectMeat = false
            );

            if (ModsConfig.AnomalyActive)
            {
                Utilities.DrawToggle(
                    ref pos,
                    width,
                    "ColonyManagerRedux.Hunting.AllowTwistedMeat".Translate(),
                    "ColonyManagerRedux.Hunting.AllowTwistedMeat.Tip".Translate(),
                    job.TriggerThreshold.ThresholdFilter.Allows(ManagerThingDefOf.Meat_Twisted),
                    () => job.AllowTwistedMeat = true,
                    () => job.AllowTwistedMeat = false
                );
            }
        }

        return pos.y - start.y;
    }

    public float DrawUnforbidCorpses(ManagerJob_GroupHunt job, Vector2 pos, float width)
    {
        var start = pos;

        Utilities.DrawToggle(
            ref pos,
            width,
            "ColonyManagerRedux.Hunting.UnforbidCorpses".Translate(),
            "ColonyManagerRedux.Hunting.UnforbidCorpses.Tip".Translate(),
            ref job.UnforbidCorpses
        );

        if (job.UnforbidCorpses)
        {
            Utilities.DrawToggle(
                ref pos,
                width,
                "ColonyManagerRedux.Hunting.UnforbidAllCorpses".Translate(),
                "ColonyManagerRedux.Hunting.UnforbidAllCorpses.Tip".Translate(),
                ref job.UnforbidAllCorpses
            );
        }

        return pos.y - start.y;
    }

    public float DrawHuntTriggerSettings(ManagerJob_GroupHunt job, Vector2 pos, float width)
    {
        var start = pos;

        Utilities.DrawToggle(
            ref pos,
            width,
            "ColonyManagerRedux.GroupHunt.AutoTriggerHunts".Translate(),
            "ColonyManagerRedux.GroupHunt.AutoTriggerHunts.Tip".Translate(),
            ref job.AutoTriggerHunts
        );

        if (job.AutoTriggerHunts)
        {
            // Weather accuracy threshold slider
            var accuracyLabel = "ColonyManagerRedux.GroupHunt.MinAccuracyThreshold".Translate(
                job.MinAccuracyThreshold.ToStringPercent()
            );
            var accuracyRect = new Rect(pos.x, pos.y, width, ListEntryHeight);
            job.MinAccuracyThreshold = Widgets.HorizontalSlider(
                accuracyRect,
                job.MinAccuracyThreshold,
                0.5f,
                1f,
                label: " ",
                leftAlignedLabel: accuracyLabel
            );
            TooltipHandler.TipRegion(
                accuracyRect,
                "ColonyManagerRedux.GroupHunt.MinAccuracyThreshold.Tip".Translate()
            );
            pos.y += ListEntryHeight;

            // Daylight threshold slider
            var daylightLabel = "ColonyManagerRedux.GroupHunt.MinDaylightThreshold".Translate(
                job.MinDaylightThreshold.ToStringPercent()
            );
            var daylightRect = new Rect(pos.x, pos.y, width, ListEntryHeight);
            job.MinDaylightThreshold = Widgets.HorizontalSlider(
                daylightRect,
                job.MinDaylightThreshold,
                0.2f,
                0.8f,
                label: " ",
                leftAlignedLabel: daylightLabel
            );
            TooltipHandler.TipRegion(
                daylightRect,
                "ColonyManagerRedux.GroupHunt.MinDaylightThreshold.Tip".Translate()
            );
            pos.y += ListEntryHeight;
        }

        return pos.y - start.y;
    }

    public override void PreOpen() => Refresh();

    protected override void Refresh()
    {
        foreach (var job in Manager.JobTracker.JobsOfType<ManagerJob_GroupHunt>())
        {
            job.RefreshAllAnimals();
        }

        SelectedGroupHuntJob?.RefreshAllAnimals();
    }
}
