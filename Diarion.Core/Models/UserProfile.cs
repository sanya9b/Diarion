using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Diarion.Models;

public enum GenderType { NotSpecified, Female, Male, Other }

public partial class UserProfile : ObservableObject
{
    public const int DefaultCycleLength = 28;
    public const int DefaultPeriodLength = 5;
    public const int DefaultStreakGraceDays = 1;
    public const int MaxStreakGraceDays = 3;
    public const int DefaultCycleReminderDaysBefore = 2;
    public const int MaxCycleReminderDaysBefore = 7;

    public Guid Id { get; set; } = Guid.NewGuid();

    [ObservableProperty] private string _name = string.Empty;

    /// <summary>
    /// Superseded by <see cref="BirthDate"/> on 2026-09-20 and no longer shown: a typed age goes stale
    /// every birthday, and nothing ever read it. Kept so old profiles still deserialize untouched.
    /// </summary>
    [ObservableProperty] private int? _age;

    /// <summary>
    /// Optional, and asked for exactly one reason: the intimate-life row and the cycle calendar are
    /// shown by age (<see cref="Services.AgeGate"/>). Stays on the device like everything else; it is
    /// not in any export or report. Null is "not told", which every gate reads as "not old enough".
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBirthDateKnown))]
    [NotifyPropertyChangedFor(nameof(IsIntimateLifeAvailable))]
    [NotifyPropertyChangedFor(nameof(ShowsIntimateLifeAgeHint))]
    [NotifyPropertyChangedFor(nameof(IsCycleFeatureAvailable))]
    [NotifyPropertyChangedFor(nameof(IsCycleTrackingActive))]
    [NotifyPropertyChangedFor(nameof(NeedsBirthDateForCycle))]
    private DateTime? _birthDate;
    [ObservableProperty] private double? _weight;
    [ObservableProperty] private int? _height;

    /// <summary>
    /// Body measurements with their history (spec 24, step D). Off until the person switches it on:
    /// the tile of the quick menu exists only with it. Every profile saved before reads as off.
    /// </summary>
    [ObservableProperty] private bool _isBodyMeasurementsEnabled;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCycleFeatureAvailable))]
    [NotifyPropertyChangedFor(nameof(IsCycleTrackingActive))]
    [NotifyPropertyChangedFor(nameof(NeedsBirthDateForCycle))]
    private GenderType _gender = GenderType.NotSpecified;

    // Налаштування завдань
    [ObservableProperty] private bool _autoMigrateUncompletedTasksEnabled = true;

    // Видимість блоків на головному екрані (за замовчуванням усі показані).
    // Значення true в ініціалізаторі гарантує, що наявні профілі без цих полів
    // (після оновлення застосунку) також відображатимуть усі блоки.
    [ObservableProperty] private bool _isMoodBlockVisible = true;
    [ObservableProperty] private bool _isSleepBlockVisible = true;
    [ObservableProperty] private bool _isHealthBlockVisible = true;
    [ObservableProperty] private bool _isFoodBlockVisible = true;
    [ObservableProperty] private bool _isHabitsBlockVisible = true;
    [ObservableProperty] private bool _isGuidedPromptBlockVisible = true;
    [ObservableProperty] private bool _isReflectionBlockVisible = true;

    /// <summary>
    /// The block «Фото» of the day (spec 24, step E). Unlike the blocks above it is off until the
    /// person switches it on, so a profile saved before it reads as off.
    /// </summary>
    [ObservableProperty] private bool _isPhotosBlockVisible;

    // Фінанси: показувати бюджети (за замовчуванням увімкнено)
    [ObservableProperty] private bool _isBudgetsEnabled = true;

    /// <summary>
    /// ISO code of the single currency every amount is shown in. Empty means the user has not chosen,
    /// and the device region answers instead — so existing profiles, which have no such field, pick up
    /// something sensible without a migration.
    /// </summary>
    [ObservableProperty] private string _currencyCode = string.Empty;

    // Фінанси: планові транзакції. Увімкнено, бо без створеного правила фіча не робить нічого;
    // тумблер потрібен, щоб її можна було зупинити, не видаляючи правил.
    [ObservableProperty] private bool _isPlannedTransactionsEnabled = true;

    // Менструальний календар
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCycleTrackingActive))]
    private bool _isMenstrualTrackingEnabled;
    [ObservableProperty] private int _cycleLength = DefaultCycleLength;
    [ObservableProperty] private int _periodLength = DefaultPeriodLength;
    [ObservableProperty] private DateTime? _lastPeriodStartDate;

    /// <summary>
    /// The day the person put the cycle on pause (spec 24, A2), date only; null is "not paused", which
    /// is also what every profile written before the field existed reads as, so an update needs no
    /// migration. On pause nothing is predicted and the cycle day is not counted
    /// (<see cref="Services.CycleForecastCalculator.Describe"/>); the recorded days, the symptoms and
    /// the statistics stay as they are. For the months without periods — a pregnancy, breastfeeding,
    /// continuous contraception — when "expected N days ago" would otherwise grow without end and the
    /// only way out was to switch the whole calendar off.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCyclePaused))]
    private DateTime? _cyclePausedSince;

    /// <summary>
    /// One notification some days before the expected period (spec 24, A3). Off until asked for, which
    /// is also what a profile written before the field existed reads as; the number of days has its
    /// default in the initializer for the same reason. When it falls is counted by
    /// <see cref="Services.CycleReminderPlanner"/>.
    /// </summary>
    [ObservableProperty] private bool _isCycleReminderEnabled;
    [ObservableProperty] private int _cycleReminderDaysBefore = DefaultCycleReminderDaysBefore;

    // Безпека
    [ObservableProperty] private bool _isBiometricAuthEnabled;

    /// <summary>
    /// What the home-screen widgets may show, if the user has chosen (spec 20, D2). Null is "not
    /// chosen", which <see cref="Widgets.WidgetPrivacyPolicy"/> turns into a default that follows the
    /// app lock — and which is also what every profile written before the field existed reads as, so
    /// an update needs no migration. Switching the lock on puts it back to null.
    /// </summary>
    [ObservableProperty] private Widgets.WidgetPrivacyLevel? _widgetPrivacyLevel;

    // Нагадування вести щоденник
    [ObservableProperty] private bool _isDailyReminderEnabled;
    [ObservableProperty] private TimeSpan _dailyReminderTime = new(20, 0, 0);

    // Прощаючі серії: скільки пропущених днів витримує серія, перш ніж обнулиться.
    // Увімкнено за замовчуванням — вимкнена фіча нікому не трапиться на очі, а число серії
    // від поблажок може лише зрости, тож наявним профілям це не шкодить.
    [ObservableProperty] private bool _isForgivingStreaksEnabled = true;
    [ObservableProperty] private int _streakGraceDays = DefaultStreakGraceDays;

    // IsAiEnabled and IsWifiOnlyModelDownload lived here for the on-device AI, removed 2026-10-21. Older
    // profiles still carry the two fields; LiteDB ignores fields the class no longer has.

    // Тренування (спека 22). Кожне поле має типове значення, правильне й для профілю, записаного
    // до появи модуля: оновлення не потребує міграції.

    /// <summary>
    /// The pace of a session (spec 22, D2). Beginner until the person says otherwise: a first
    /// session that is too easy costs two taps on "easy", one that is too hard can cost a knee.
    /// </summary>
    [ObservableProperty] private Workouts.WorkoutLevel _workoutLevel = Workouts.WorkoutLevel.Beginner;

    /// <summary>
    /// The level of the workouts by sets on the bar and the dip bars (spec 22, R19; the owner,
    /// 2026-12-20: a level of their own, which leaves the pace of the circuits alone). It gives
    /// the numbers of a set and, for the beginner, the easier forms. Beginner until the person
    /// says otherwise: its forms need no pull-up yet.
    /// </summary>
    [ObservableProperty] private Workouts.WorkoutLevel _workoutBarLevel = Workouts.WorkoutLevel.Beginner;

    /// <summary>
    /// The workout last chosen on the module's screen (owner, 2026-12-08: more programs than the
    /// classic circuit). Null until the person picks one: the screen then shows its first.
    /// </summary>
    [ObservableProperty] private string? _workoutId;

    // Розминка й розтяжка (D3): вибір запам'ятовується.
    [ObservableProperty] private bool _isWorkoutWarmupEnabled;
    [ObservableProperty] private bool _isWorkoutStretchEnabled;

    // Голос і сигнали (D4) вимикаються окремо.
    [ObservableProperty] private bool _isWorkoutVoiceEnabled = true;
    [ObservableProperty] private bool _isWorkoutSoundsEnabled = true;

    // Одне нагадування на день тренування (D8).
    [ObservableProperty] private bool _isWorkoutReminderEnabled;
    [ObservableProperty] private TimeSpan _workoutReminderTime = new(18, 0, 0);

    // Блок «Тренування» на екрані дня (D8, R11). Як і решта блоків, типово показаний: значення
    // в ініціалізаторі дістається і профілям, збереженим до появи поля.
    [ObservableProperty] private bool _isWorkoutBlockVisible = true;

    /// <summary>
    /// When the person agreed to the health notice shown before the first session (spec 22, D16);
    /// null until then, which is also what every older profile reads as.
    /// </summary>
    [ObservableProperty] private DateTime? _workoutDisclaimerAcceptedAt;

    /// <summary>
    /// The figure the person chose (spec 22, D17); null is "not chosen", and then
    /// <see cref="GetWorkoutFigure"/> answers from the gender above.
    /// </summary>
    [ObservableProperty] private Workouts.ExerciseFigure? _workoutFigure;

    /// <summary>
    /// The four colours of the figure as "#RRGGBB"; null is "not chosen", and the figure keeps the
    /// colour its model carries. They follow no theme and go nowhere but this profile. Null rather
    /// than an empty string because that is what LiteDB hands back for an empty string anyway.
    /// </summary>
    [ObservableProperty] private string? _workoutSkinColor;
    [ObservableProperty] private string? _workoutHairColor;
    [ObservableProperty] private string? _workoutShirtColor;
    [ObservableProperty] private string? _workoutShortsColor;

    // Сортування меню
    [ObservableProperty] private System.Collections.Generic.List<string>? _quickMenuOrder;

    /// <summary>
    /// Which version of the home-screen guide this profile has already been walked through. Zero is
    /// "none", which is also what LiteDB returns for every profile written before the field existed —
    /// so an update offers the guide once and needs no migration. The rule lives in
    /// <see cref="Services.TourService"/>; nothing outside it should compare this number.
    /// </summary>
    [ObservableProperty] private int _tourVersionSeen;

    /// <summary>The same marker for the statistics guide. See <see cref="TourVersionSeen"/>.</summary>
    [ObservableProperty] private int _statsTourVersionSeen;

    /// <summary>The same marker for the settings guide. See <see cref="TourVersionSeen"/>.</summary>
    [ObservableProperty] private int _settingsTourVersionSeen;

    /// <summary>
    /// When the App Store rating sheet was last requested (date only); null until the first ask. On the
    /// profile rather than in device preferences so the quiet period survives a restore from backup.
    /// </summary>
    [ObservableProperty] private DateTime? _reviewPromptedAt;

    // InsightPathHiddenBelowMilestone and IsInsightPathEnabled lived here until 2026-10-21, for the path to the
    // first hypothesis under the date (spec 17). The strip gave way to the streak tile; profiles saved
    // before still carry the two fields, and LiteDB ignores fields the class no longer has.

    public bool IsBirthDateKnown => BirthDate.HasValue;

    /// <summary>The intimate-life row of the health block: 18 and over, and only once the date is told.</summary>
    public bool IsIntimateLifeAvailable
        => Services.AgeGate.IsAtLeast(BirthDate, Services.AgeGate.IntimateLifeMinimumAge, DateTime.Today);

    /// <summary>
    /// The one-line hint that stands in for the intimate-life row while the birth date is unknown.
    /// Deliberately not shown when the date is known and too young: a row that says "not for you
    /// yet" is an invitation to lie about the date, and there is nothing to gain by advertising it.
    /// </summary>
    public bool ShowsIntimateLifeAgeHint => !IsBirthDateKnown;

    /// <summary>Whether the cycle feature is offered at all. Hidden for men rather than merely switched
    /// off, so it never has to be dismissed; the stored flag and logged days survive untouched, and a
    /// mis-set gender is fully reversible. Since 2026-09-20 also hidden under 14 — and until the birth
    /// date is told at all — by the same reversible rule: the flag and the logged days stay put.</summary>
    public bool IsCycleFeatureAvailable
        => Gender != GenderType.Male
           && Services.AgeGate.IsAtLeast(BirthDate, Services.AgeGate.CycleMinimumAge, DateTime.Today);

    /// <summary>The settings card that explains why the cycle card is missing: not a man, and no date yet.</summary>
    public bool NeedsBirthDateForCycle => Gender != GenderType.Male && !IsBirthDateKnown;

    /// <summary>The one flag every consumer should read — availability and the user's choice together.</summary>
    public bool IsCycleTrackingActive => IsCycleFeatureAvailable && IsMenstrualTrackingEnabled;

    public bool IsCyclePaused => CyclePausedSince.HasValue;

    /// <summary>
    /// A newly recorded period that began on the day of the pause or later is what the pause was waiting
    /// for, and ends it. One that began earlier does not: that is history being filled in. Whether the
    /// recorded days began a period at all, or went on with one already on record, is the caller's to
    /// find out (<see cref="Services.CycleForecastCalculator.PeriodBegunBy"/>): a pause that ended on
    /// one more day of the period she paused in would bring the forecast back to someone who had just
    /// asked it to be quiet.
    /// </summary>
    /// <returns>True when the pause ended, so the profile needs saving.</returns>
    public bool EndCyclePauseIfPeriodBegan(DateTime periodStart)
    {
        if (CyclePausedSince is not DateTime since || periodStart.Date < since.Date) return false;

        CyclePausedSince = null;
        return true;
    }

    /// <summary>The currency to display in: the chosen one, or what the device suggests.</summary>
    public string GetEffectiveCurrencyCode()
        => string.IsNullOrWhiteSpace(CurrencyCode)
            ? Services.MoneyFormatter.DeviceDefaultCode()
            : CurrencyCode;

    /// <summary>The figure that shows the exercises: the chosen one, or the one the gender gives (spec 22, D17).</summary>
    public Workouts.ExerciseFigure GetWorkoutFigure()
        => WorkoutFigure ?? Workouts.FigureAppearance.DefaultFigure(Gender);

    /// <summary>What a session starts with unless the person changes it on the screen before the start.</summary>
    public Workouts.WorkoutOptions GetWorkoutOptions() => new()
    {
        Warmup = IsWorkoutWarmupEnabled,
        Stretch = IsWorkoutStretchEnabled
    };

    public int GetNormalizedCycleLength()
    {
        return CycleLength > 0 ? CycleLength : DefaultCycleLength;
    }

    public int GetNormalizedPeriodLength()
    {
        var cycleLength = GetNormalizedCycleLength();
        var periodLength = PeriodLength > 0 ? PeriodLength : DefaultPeriodLength;
        return Math.Min(periodLength, cycleLength);
    }

    /// <summary>How many days before the expected period the reminder comes: one to a week.</summary>
    public int GetNormalizedCycleReminderDaysBefore()
        => CycleReminderDaysBefore <= 0
            ? DefaultCycleReminderDaysBefore
            : Math.Min(CycleReminderDaysBefore, MaxCycleReminderDaysBefore);

    /// <summary>Missed days a streak may forgive; zero when the feature is off, so callers need no branch.</summary>
    public int GetEffectiveStreakGrace()
        => IsForgivingStreaksEnabled ? Math.Clamp(StreakGraceDays, 0, MaxStreakGraceDays) : 0;

    public bool NormalizeStreakSettings()
    {
        var normalized = Math.Clamp(StreakGraceDays, 0, MaxStreakGraceDays);
        var changed = StreakGraceDays != normalized;

        StreakGraceDays = normalized;

        return changed;
    }

    public bool NormalizeCycleSettings()
    {
        var normalizedCycleLength = GetNormalizedCycleLength();
        var normalizedPeriodLength = GetNormalizedPeriodLength();
        var changed = CycleLength != normalizedCycleLength || PeriodLength != normalizedPeriodLength;

        CycleLength = normalizedCycleLength;
        PeriodLength = normalizedPeriodLength;

        return changed;
    }
}