#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;

namespace SimSharp.Processes {
  /// <summary>
  /// The state of a single entity while it moves through a flow, most notably the attached resources.
  /// </summary>
  public sealed class FlowContext {
    private sealed class Attachment {
      public IObservableResource Resource;
      public Func<Request> CreateRequest;
      public Action<Request> Release;
      public PreemptionPolicy Policy;
      public Request Request;
      // Whether the interrupt that tells about the preemption has been handled
      public bool IsLost;

      public bool IsPreempted { get { return Request is PreemptiveRequest x && x.IsPreempted; } }
    }

    private readonly List<Attachment> attachments = new List<Attachment>();
    // Each preemption interrupts the process, but the first interrupt already reveals all of them
    private int expectedInterrupts;

    public Simulation Environment { get; }

    /// <summary>
    /// The process in which the entity moves through the flow.
    /// </summary>
    public Process Process { get; }

    /// <summary>
    /// The time at which the entity entered the flow.
    /// </summary>
    public SimTime StartTime { get; }

    /// <summary>
    /// Whether the process was interrupted, or has waited for an event that failed, and this has not been handled yet.
    /// </summary>
    /// <remarks>
    /// The entity fails if a step ends or yields another event in this state. Steps may call
    /// <see cref="HandlePreemption"/> or <see cref="SimSharp.Process.HandleFault"/> to prevent this.
    /// </remarks>
    public bool IsInterrupted { get { return !Process.IsOk; } }

    /// <summary>
    /// Whether, since the current step has started, a resource with <see cref="PreemptionPolicy.Restart"/> was lost.
    /// </summary>
    public bool MustRestart { get; internal set; }

    internal FlowContext(Simulation environment, Process process) {
      Environment = environment;
      Process = process;
      StartTime = environment.NowT;
    }

    /// <summary>
    /// Whether the resource is attached, which includes that it was lost and is requested again.
    /// </summary>
    public bool IsAttached(IObservableResource resource) {
      return Find(resource) != null;
    }

    /// <summary>
    /// The request by which the resource was attached most recently. For a <see cref="ResourcePool"/>,
    /// the value of the request is the individual resource.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the resource is not attached.</exception>
    public Request GetRequest(IObservableResource resource) {
      return FindOrThrow(resource).Request;
    }

    /// <summary>
    /// Handles an interrupt if its cause is that an attached resource was lost, and the resource should be requested again.
    /// </summary>
    /// <remarks>
    /// If this returns true, the events of <see cref="Reattach"/> have to be yielded in order to get the resource back.
    /// </remarks>
    /// <returns>False if there is no interrupt, or if it has not been handled.</returns>
    public bool HandlePreemption() {
      if (!IsInterrupted || !(Process.Value is Preempted)) return false;
      var lost = 0;
      foreach (var x in attachments) {
        if (x.IsLost || !x.IsPreempted) continue;
        if (x.Policy == PreemptionPolicy.Fail) return false;
        lost++;
      }
      if (lost == 0) {
        // Someone else's request was preempted, unless the reason was already discovered before
        if (expectedInterrupts == 0) return false;
        expectedInterrupts--;
      } else expectedInterrupts += lost - 1;

      foreach (var x in attachments) {
        if (x.IsLost || !x.IsPreempted) continue;
        x.IsLost = true;
        if (x.Policy == PreemptionPolicy.Restart) MustRestart = true;
      }
      return Process.HandleFault();
    }

    /// <summary>
    /// Waits until all attached resources are obtained, and requests those again that were lost.
    /// </summary>
    /// <remarks>
    /// If <see cref="IsInterrupted"/> is true afterwards, the resources could not be obtained.
    /// </remarks>
    public IEnumerable<Event> Reattach() {
      while (true) {
        // All requests are made before waiting for any of them
        Request pending = null;
        foreach (var x in attachments) {
          if (x.IsLost) {
            x.Release(x.Request);
            x.Request = x.CreateRequest();
            x.IsLost = false;
          }
          if (pending == null && !x.Request.IsProcessed) pending = x.Request;
        }
        if (pending == null) yield break;
        yield return pending;
        if (IsInterrupted && !HandlePreemption()) yield break;
      }
    }

    internal void Attach<T>(IResourceAdapter<T> adapter, T entity, PreemptionPolicy policy) {
      attachments.Add(new Attachment {
        Resource = adapter.Resource,
        CreateRequest = () => adapter.Request(entity),
        Release = adapter.Release,
        Policy = policy,
        Request = adapter.Request(entity)
      });
    }

    internal void Detach(IObservableResource resource) {
      var attachment = FindOrThrow(resource);
      attachments.Remove(attachment);
      // The entity was faster than the interrupt
      if (attachment.IsPreempted && !attachment.IsLost) expectedInterrupts++;
      attachment.Release(attachment.Request);
    }

    internal void DetachAll() {
      for (var i = attachments.Count - 1; i >= 0; i--)
        attachments[i].Release(attachments[i].Request);
      attachments.Clear();
    }

    private Attachment Find(IObservableResource resource) {
      return attachments.FindLast(x => ReferenceEquals(x.Resource, resource));
    }

    private Attachment FindOrThrow(IObservableResource resource) {
      return Find(resource) ?? throw new InvalidOperationException("The resource is not attached to the entity.");
    }
  }
}
