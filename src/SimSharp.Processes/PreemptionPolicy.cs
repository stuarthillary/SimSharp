#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

namespace SimSharp.Processes {
  /// <summary>
  /// What an entity does when an attached resource is taken from it by a more important request.
  /// </summary>
  /// <remarks>
  /// If the resource is requested again, the entity is served before all others of the same priority that
  /// have requested it later.
  /// </remarks>
  public enum PreemptionPolicy {
    /// <summary>The entity fails and releases all of its resources.</summary>
    Fail,
    /// <summary>The entity requests the resource again and continues with the remaining delay.</summary>
    Resume,
    /// <summary>The entity requests the resource again and repeats the whole delay.</summary>
    Restart
  }
}
