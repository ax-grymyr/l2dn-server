using L2Dn.NpcContracts;

namespace L2Dn.NpcBrain;

/// <summary>
/// One immutable point in a piecewise-linear utility response curve.
/// Inputs use the unit of the selected context fact; utility is fixed-point 0..1000.
/// </summary>
internal readonly record struct NpcUtilityCurvePoint(int Input, int Utility);

/// <summary>
/// Immutable piecewise-linear response curve. Validation and the defensive copy happen
/// once during construction; Evaluate performs only deterministic array reads and integer math.
/// </summary>
internal sealed class NpcUtilityCurve
{
    public const int MinimumUtility = 0;
    public const int MaximumUtility = 1000;

    private readonly NpcUtilityCurvePoint[] _points;

    public NpcUtilityCurve(params NpcUtilityCurvePoint[] points)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (points.Length < 2)
        {
            throw new ArgumentException("A utility curve requires at least two points.", nameof(points));
        }

        for (int index = 0; index < points.Length; index++)
        {
            NpcUtilityCurvePoint point = points[index];
            if (point.Utility is < MinimumUtility or > MaximumUtility)
            {
                throw new ArgumentOutOfRangeException(nameof(points), point.Utility,
                    $"Curve utility must be between {MinimumUtility} and {MaximumUtility}.");
            }

            if (index > 0 && points[index - 1].Input >= point.Input)
            {
                throw new ArgumentException(
                    "Utility curve inputs must be strictly increasing and cannot contain duplicates.",
                    nameof(points));
            }
        }

        _points = (NpcUtilityCurvePoint[])points.Clone();
    }

    public int Evaluate(int input)
    {
        NpcUtilityCurvePoint first = _points[0];
        if (input <= first.Input)
        {
            return first.Utility;
        }

        NpcUtilityCurvePoint last = _points[^1];
        if (input >= last.Input)
        {
            return last.Utility;
        }

        for (int index = 1; index < _points.Length; index++)
        {
            NpcUtilityCurvePoint right = _points[index];
            if (input > right.Input)
            {
                continue;
            }

            NpcUtilityCurvePoint left = _points[index - 1];
            long inputOffset = (long)input - left.Input;
            long utilityDelta = (long)right.Utility - left.Utility;
            long inputSpan = (long)right.Input - left.Input;
            return left.Utility + (int)(inputOffset * utilityDelta / inputSpan);
        }

        // Construction validation makes this unreachable; retain a bounded deterministic fallback.
        return last.Utility;
    }
}

/// <summary>
/// Selects one integer fact from the allocation-free strategy evaluation context.
/// Static method groups are resolved when considerations are built, never during Think.
/// </summary>
internal delegate int NpcUtilityInputSelector(in NpcStrategyEvaluationContext context);

/// <summary>
/// Immutable utility input: selector -> response curve -> fixed-point weight.
/// Weight zero explicitly disables the consideration without changing its configuration shape.
/// </summary>
internal readonly record struct NpcUtilityConsideration
{
    public NpcUtilityInputSelector InputSelector { get; }
    public NpcUtilityCurve Curve { get; }
    public int Weight { get; }

    public NpcUtilityConsideration(
        NpcUtilityInputSelector inputSelector,
        NpcUtilityCurve curve,
        int weight)
    {
        ArgumentNullException.ThrowIfNull(inputSelector);
        ArgumentNullException.ThrowIfNull(curve);

        if (weight is < NpcUtilityCurve.MinimumUtility or > NpcUtilityCurve.MaximumUtility)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight,
                $"Consideration weight must be between {NpcUtilityCurve.MinimumUtility} and " +
                $"{NpcUtilityCurve.MaximumUtility}.");
        }

        InputSelector = inputSelector;
        Curve = curve;
        Weight = weight;
    }

    public int Evaluate(in NpcStrategyEvaluationContext context) =>
        Curve.Evaluate(InputSelector(in context));
}

/// <summary>
/// Fixed posture predispositions for one Phase 4B strategy style.
/// Neutral is intentionally absent because it never competes in utility evaluation.
/// </summary>
internal readonly record struct NpcPosturePriorTable
{
    public static NpcPosturePriorTable Balanced { get; } = new(500, 500, 400, 250);
    public static NpcPosturePriorTable AggressivePressure { get; } = new(650, 350, 250, 100);
    public static NpcPosturePriorTable RangedControl { get; } = new(400, 700, 300, 200);
    public static NpcPosturePriorTable Survival { get; } = new(300, 350, 600, 450);

    public int Pressure { get; }
    public int ControlRange { get; }
    public int Recover { get; }
    public int Disengage { get; }

    public NpcPosturePriorTable(int pressure, int controlRange, int recover, int disengage)
    {
        ValidatePrior(pressure, nameof(pressure));
        ValidatePrior(controlRange, nameof(controlRange));
        ValidatePrior(recover, nameof(recover));
        ValidatePrior(disengage, nameof(disengage));

        Pressure = pressure;
        ControlRange = controlRange;
        Recover = recover;
        Disengage = disengage;
    }

    public static NpcPosturePriorTable Resolve(NpcStrategyArchetype style) => style switch
    {
        NpcStrategyArchetype.Balanced => Balanced,
        NpcStrategyArchetype.AggressivePressure => AggressivePressure,
        NpcStrategyArchetype.RangedControl => RangedControl,
        NpcStrategyArchetype.Survival => Survival,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown strategy style.")
    };

    public int GetPrior(NpcStrategicPosture posture) => posture switch
    {
        NpcStrategicPosture.Pressure => Pressure,
        NpcStrategicPosture.ControlRange => ControlRange,
        NpcStrategicPosture.Recover => Recover,
        NpcStrategicPosture.Disengage => Disengage,
        NpcStrategicPosture.Neutral => throw new ArgumentOutOfRangeException(nameof(posture), posture,
            "Neutral does not participate in utility evaluation."),
        _ => throw new ArgumentOutOfRangeException(nameof(posture), posture, "Unknown strategic posture.")
    };

    private static void ValidatePrior(int prior, string parameterName)
    {
        if (prior is < NpcUtilityCurve.MinimumUtility or > NpcUtilityCurve.MaximumUtility)
        {
            throw new ArgumentOutOfRangeException(parameterName, prior,
                $"Posture prior must be between {NpcUtilityCurve.MinimumUtility} and " +
                $"{NpcUtilityCurve.MaximumUtility}.");
        }
    }
}
