#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SimSharp.Models {
  /// <summary>
  /// A duration that may be random. All parameters are in the <see cref="ModelTimeUnit"/> of the model.
  /// </summary>
  [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
  [JsonDerivedType(typeof(ConstantDuration), "constant")]
  [JsonDerivedType(typeof(UniformDuration), "uniform")]
  [JsonDerivedType(typeof(TriangularDuration), "triangular")]
  [JsonDerivedType(typeof(ExponentialDuration), "exponential")]
  [JsonDerivedType(typeof(NormalDuration), "normal")]
  [JsonDerivedType(typeof(LogNormalDuration), "logNormal")]
  public abstract class ModelDuration {
    // prevents overflows, also for samples that are much longer than the mean
    private static readonly TimeSpan Limit = TimeSpan.FromDays(100 * 366);

    private protected ModelDuration() { }

    /// <summary>Whether the duration is always 0.</summary>
    internal virtual bool IsZero => false;

    /// <summary>Returns what is wrong with the parameters.</summary>
    internal abstract IEnumerable<string> GetProblems(ModelTimeUnit unit);

    /// <summary>The parameters must be valid.</summary>
    internal abstract IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit);

    internal static TimeSpan GetLength(ModelTimeUnit unit) {
      switch (unit) {
        case ModelTimeUnit.Seconds: return TimeSpan.FromSeconds(1);
        case ModelTimeUnit.Minutes: return TimeSpan.FromMinutes(1);
        case ModelTimeUnit.Hours: return TimeSpan.FromHours(1);
        case ModelTimeUnit.Days: return TimeSpan.FromDays(1);
        default: throw new ArgumentOutOfRangeException(nameof(unit));
      }
    }

    internal static TimeSpan ToTimeSpan(double value, ModelTimeUnit unit) {
      return TimeSpan.FromTicks((long)Math.Round(value * GetLength(unit).Ticks));
    }

    /// <summary>Returns null if the value can be used.</summary>
    internal static string GetProblem(string name, double value, ModelTimeUnit unit, bool allowZero) {
      if (!double.IsFinite(value)) return $"The {name} must be a number.";
      if (value < 0) return $"The {name} must not be negative.";
      if (value * GetLength(unit).Ticks > Limit.Ticks) return $"The {name} must not be longer than 100 years.";
      if (!allowZero && ToTimeSpan(value, unit) == TimeSpan.Zero) return $"The {name} must be greater than 0.";
      return null;
    }

    private protected static IEnumerable<string> GetProblems(ModelTimeUnit unit, bool allowZero, params (string Name, double Value)[] parameters) {
      foreach (var (name, value) in parameters) {
        var problem = GetProblem(name, value, unit, allowZero);
        if (problem != null) yield return problem;
      }
    }
  }

  public sealed class ConstantDuration : ModelDuration {
    public double Value { get; set; }

    internal override bool IsZero => Value == 0;
    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit) {
      // a tiny value would be rounded to 0
      return GetProblems(unit, Value == 0, ("value", Value));
    }
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit) => new Constant<TimeSpan>(ToTimeSpan(Value, unit));
  }

  public sealed class UniformDuration : ModelDuration {
    public double Min { get; set; }
    public double Max { get; set; }

    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit) {
      foreach (var x in GetProblems(unit, true, ("minimum", Min), ("maximum", Max))) yield return x;
      if (Min >= Max) yield return "The minimum must be less than the maximum.";
      else foreach (var x in GetProblems(unit, false, ("difference between the minimum and the maximum", Max - Min))) yield return x;
    }
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit) => new UniformTime(ToTimeSpan(Min, unit), ToTimeSpan(Max, unit));
  }

  public sealed class TriangularDuration : ModelDuration {
    public double Min { get; set; }
    /// <summary>The most likely value.</summary>
    public double Mode { get; set; }
    public double Max { get; set; }

    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit) {
      foreach (var x in GetProblems(unit, true, ("minimum", Min), ("mode", Mode), ("maximum", Max))) yield return x;
      if (Min >= Max) yield return "The minimum must be less than the maximum.";
      else {
        foreach (var x in GetProblems(unit, false, ("difference between the minimum and the maximum", Max - Min))) yield return x;
        if (Mode < Min || Mode > Max) yield return "The mode must be between the minimum and the maximum.";
      }
    }
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit)
      => new TriangularTime(ToTimeSpan(Min, unit), ToTimeSpan(Max, unit), ToTimeSpan(Mode, unit));
  }

  public sealed class ExponentialDuration : ModelDuration {
    public double Mean { get; set; }

    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit) => GetProblems(unit, false, ("mean", Mean));
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit) => new ExponentialTime(ToTimeSpan(Mean, unit));
  }

  /// <summary>
  /// Symmetric around the mean. Values that are not positive are replaced by others, so that the actual
  /// mean is greater if the standard deviation is large.
  /// </summary>
  public sealed class NormalDuration : ModelDuration {
    public double Mean { get; set; }
    public double StandardDeviation { get; set; }

    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit)
      => GetProblems(unit, false, ("mean", Mean), ("standard deviation", StandardDeviation));
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit)
      => Distributions.POS(new NormalTime(ToTimeSpan(Mean, unit), ToTimeSpan(StandardDeviation, unit)));
  }

  /// <summary>
  /// Mostly short durations and a few long ones, e.g., of repairs.
  /// </summary>
  public sealed class LogNormalDuration : ModelDuration {
    public double Mean { get; set; }
    public double StandardDeviation { get; set; }

    internal override IEnumerable<string> GetProblems(ModelTimeUnit unit)
      => GetProblems(unit, false, ("mean", Mean), ("standard deviation", StandardDeviation));
    internal override IDistribution<TimeSpan> ToDistribution(ModelTimeUnit unit) => new LogNormalTime(ToTimeSpan(Mean, unit), ToTimeSpan(StandardDeviation, unit));
  }
}
