#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

namespace SimSharp.Processes {
  /// <summary>
  /// Tells how an entity has ended that is part of another one.
  /// </summary>
  internal sealed class FlowOutcome {
    public FlowContext Context;
    public bool HasLeft { get { return Context != null && Context.HasLeft; } }
  }
}
