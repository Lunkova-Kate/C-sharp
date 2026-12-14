namespace MasterOfSkipping;

using System;
using System.Numerics;

public sealed class MyStrategy : ISkipStrategy
{
    private const int SubjectCount = 6;
    private const int HypothesisCount = 21;
    private const int AllHypothesesMask = (1 << HypothesisCount) - 1;
    private const int AskedStateCount = 1 << SubjectCount;

    private const int YesterdayHypMask = (1 << SubjectCount) - 1;

    private const double RandomWeight = 1.0 / 3.0;
    private const double YesterdayWeight = 1.0 / 18.0;
    private const double XorWeight = 1.0 / 45.0;
    private static readonly byte[] SubjectsUsedByHypothesis = BuildHypotheses();

    private static readonly int[] AskingHypothesesByState = BuildAskingHypothesesByState();

    private readonly int[] _possibleHypotheses = new int[SubjectCount];

    private readonly bool[] _decision = new bool[SubjectCount];
    private readonly int _firstDay;

    private IReadOnlyStudentHistory? _currentHistory;
    private int _processedDays;
    private int _skippedClasses;
    private byte _askedYesterday;

    // public MyStrategy() : this(firstDay: 1)
    // {
    // }

    public MyStrategy(int firstDay)
    {
        if (firstDay is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(firstDay), "The first day must be 0 or 1.");
        }

        _firstDay = firstDay;
        Reset(null);
    }

     public string Name => "My Strategy";

    private static double GetHypothesisWeight(int hypotheses)
    {
        int yesterdayCount = BitOperations.PopCount((uint)(hypotheses & YesterdayHypMask));
        int xorCount = BitOperations.PopCount((uint)(hypotheses & ~YesterdayHypMask));
        return yesterdayCount * YesterdayWeight + xorCount * XorWeight;
    }

    public bool[] DecideDay(int currentDay, IReadOnlyStudentHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (currentDay < _firstDay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currentDay),
                "Day cannot precede the first day of the semester.");
        }

        int completedDays = currentDay - _firstDay;
        if (completedDays == 0 || !ReferenceEquals(_currentHistory, history) || completedDays < _processedDays)
        {
            Reset(history);
        }

        ProcessNewDays(completedDays, history);
        double risk = GetRiskThreshold(completedDays);
        double randomWeight = RandomWeight * Math.Pow(0.5, completedDays);
        int askingToday = AskingHypothesesByState[_askedYesterday];

        for (int subject = 0; subject < SubjectCount; ++subject)
        {
            int possible = _possibleHypotheses[subject];
            int asking = possible & askingToday;

            double detWeight = GetHypothesisWeight(possible);
            double askingWeight = GetHypothesisWeight(asking);
            double askProbability = (askingWeight + randomWeight * 0.5) / (detWeight + randomWeight);

            _decision[subject] = askProbability >= risk;
        }

        return _decision;
    }

    private double GetRiskThreshold(int completedDays)
    {
        double original = completedDays == 11 && completedDays + _skippedClasses <= 15
            ? 0.0037
            : 0.003;
        if (completedDays is < 8 or > 11)
        {
            return original;
        }

        int randomOnly = 0;
        foreach (int hypotheses in _possibleHypotheses)
        {
            if (hypotheses == 0)
            {
                ++randomOnly;
            }
        }


        return (completedDays, randomOnly) switch
        {
            (8, 1) => 0.00355,
            (9, 1) => 0.0025,
            (10, 2 or 3) => 0.0039,
            (11, 1) => 0.0019,
            _ => original
        };
    }

    private void ProcessNewDays(int completedDays, IReadOnlyStudentHistory history)
    {
        while (_processedDays < completedDays)
        {
            int historyDay = _firstDay + _processedDays;
            byte askedToday = ReadAskedMask(historyDay, history, out int skippedThatDay);
            _skippedClasses += skippedThatDay;
            int askingHypotheses = AskingHypothesesByState[_askedYesterday];
            int notAskingHypotheses = AllHypothesesMask ^ askingHypotheses;

            for (int subject = 0; subject < SubjectCount; ++subject)
            {
                bool wasAsked = (askedToday & (1 << subject)) != 0;

                _possibleHypotheses[subject] &= wasAsked
                    ? askingHypotheses
                    : notAskingHypotheses;
            }

            _askedYesterday = askedToday;
            ++_processedDays;
        }
    }

    private static byte ReadAskedMask(
        int day,
        IReadOnlyStudentHistory history, out int skippedThatDay)
    {
        byte asked = 0;
        skippedThatDay = 0;

        for (int subjectIndex = 0; subjectIndex < SubjectCount; ++subjectIndex)
        {
            var subject = (Subject)subjectIndex;

            if (!history.Attended(day, subject))
            {
                ++skippedThatDay;
            }
            else if (history.WasAsked(day, subject) == true)
            {
                asked |= (byte)(1 << subjectIndex);
            }
        }

        return asked;
    }

    private void Reset(IReadOnlyStudentHistory? history)
    {
        _currentHistory = history;
        _processedDays = 0;
        _skippedClasses = 0;
        _askedYesterday = 0;
        Array.Fill(_possibleHypotheses, AllHypothesesMask);
        Array.Fill(_decision, true);
    }

    private static bool Predict(byte askedYesterday, byte hypothesis)
    {
        int matchingAskedSubjects = askedYesterday & hypothesis;

        return matchingAskedSubjects != 0 &&
               (matchingAskedSubjects & (matchingAskedSubjects - 1)) == 0;
    }

    private static byte[] BuildHypotheses()
    {
        var hypotheses = new byte[HypothesisCount];
        int index = 0;

        for (int subject = 0; subject < SubjectCount; ++subject)
        {
            hypotheses[index++] = (byte)(1 << subject);
        }

        for (int first = 0; first < SubjectCount; ++first)
        {
            for (int second = first + 1; second < SubjectCount; ++second)
            {
                hypotheses[index++] = (byte)((1 << first) | (1 << second));
            }
        }

        return hypotheses;
    }

    private static int[] BuildAskingHypothesesByState()
    {
        var result = new int[AskedStateCount];

        for (int askedState = 0; askedState < AskedStateCount; ++askedState)
        {
            int askingHypotheses = 0;

            for (int hypothesisIndex = 0;
                 hypothesisIndex < HypothesisCount;
                 ++hypothesisIndex)
            {
                if (Predict(
                        (byte)askedState,
                        SubjectsUsedByHypothesis[hypothesisIndex]))
                {
                    askingHypotheses |= 1 << hypothesisIndex;
                }
            }

            result[askedState] = askingHypotheses;
        }

        return result;
    }
}
