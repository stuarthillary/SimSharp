#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

namespace SimSharp {
  /// <summary>
  /// The order in which the elements of a queue are considered.
  /// </summary>
  public enum QueuePolicy {
    /// <summary>First in, first out.</summary>
    Fifo,
    /// <summary>Last in, first out.</summary>
    Lifo,
    /// <summary>Smaller priority values come first, those with the same priority are in FIFO order.</summary>
    Priority,
    /// <summary>Each element is inserted at a random position, which it keeps relative to the others.</summary>
    Random
  }
}
