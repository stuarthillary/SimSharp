#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// An exception that is thrown when a step should be performed, but no events are scheduled.
  /// </summary>
  public class EmptyScheduleException : InvalidOperationException {
    public EmptyScheduleException()
      : base("There is no event that could be processed, because none are scheduled.") { }
  }
}
