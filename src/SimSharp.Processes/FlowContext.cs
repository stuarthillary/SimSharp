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
    private abstract class Attachment {
      public long Id;
      public IObservableResource Resource;
      public PreemptionPolicy Policy;
      public Request Request;
      // Whether the interrupt that tells about the preemption has been handled
      public bool IsLost;

      public bool IsPreempted { get { return Request is PreemptiveRequest x && x.IsPreempted; } }

      public abstract void MakeRequest();
      public abstract void Release();
    }

    private sealed class Attachment<T> : Attachment {
      public IResourceAdapter<T> Adapter;
      public T Entity;

      public override void MakeRequest() => Request = Adapter.Request(Entity, Request);
      public override void Release() => Adapter.Release(Request);
    }

    private readonly List<Attachment> attachments = new List<Attachment>();
    // Each preemption interrupts the process, but the first interrupt already reveals all of them
    private int expectedInterrupts;
    private long lastId;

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
    /// Whether the entity leaves the flow without completing the remaining steps.
    /// </summary>
    public bool HasLeft { get; private set; }

    // The remainder of a step must not be executed
    internal bool IsStopped { get { return HasLeft || IsInterrupted; } }

    /// <summary>
    /// Whether, since the current step has started, a resource with <see cref="PreemptionPolicy.Restart"/> was lost.
    /// </summary>
    public bool MustRestart { get; internal set; }

    // The current delay, an entity is only delayed by one step at a time
    internal SimTime DelayStart;
    internal SimDuration DelayDuration;

    internal FlowContext(Simulation environment, Process process) {
      Environment = environment;
      Process = process;
      StartTime = environment.NowT;
    }

    /// <summary>
    /// Lets the entity leave the flow, including all flows that this is a part of. The current step should
    /// end afterwards. In contrast to a failure, the process of the entity succeeds.
    /// </summary>
    public void Leave() {
      HasLeft = true;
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
        var pending = GetPendingRequest();
        if (pending == null) yield break;
        yield return pending;
        if (IsInterrupted && !HandlePreemption()) yield break;
      }
    }

    /// <summary>
    /// Waits for an event. If attached resources are lost in the meantime, they are requested again.
    /// </summary>
    /// <remarks>
    /// If <see cref="IsInterrupted"/> is true afterwards, the event has failed or the entity was interrupted for another reason.
    /// </remarks>
    public IEnumerable<Event> WaitFor(Event @event) {
      while (true) {
        yield return @event;
        if (!IsInterrupted) yield break;
        if (@event.IsProcessed && !@event.IsOk || !HandlePreemption()) yield break;
        foreach (var x in Reattach()) yield return x;
        if (IsInterrupted) yield break;
        // The event is yielded again even if it was processed, because it might have failed
      }
    }

    /// <summary>
    /// Requests the resources again that were lost, and returns the first request to wait for.
    /// </summary>
    internal Request GetPendingRequest() {
      // All requests are made before waiting for any of them
      Request pending = null;
      foreach (var x in attachments) {
        if (x.IsLost) {
          x.Release();
          x.MakeRequest();
          x.IsLost = false;
        }
        if (pending == null && !x.Request.IsProcessed) pending = x.Request;
      }
      return pending;
    }

    internal Request Attach<T>(IResourceAdapter<T> adapter, T entity, PreemptionPolicy policy) {
      var attachment = new Attachment<T> { Id = ++lastId, Resource = adapter.Resource, Policy = policy, Adapter = adapter, Entity = entity };
      attachment.MakeRequest();
      attachments.Add(attachment);
      return attachment.Request;
    }

    internal void Detach(IObservableResource resource) {
      Detach(FindOrThrow(resource));
    }

    private void Detach(Attachment attachment) {
      attachments.Remove(attachment);
      // The entity was faster than the interrupt
      if (attachment.IsPreempted && !attachment.IsLost) expectedInterrupts++;
      attachment.Release();
    }

    /// <summary>
    /// Identifies the resources that are attached from now on, see <see cref="DetachSince"/>.
    /// </summary>
    internal long Mark() => lastId;

    internal void DetachSince(long mark) {
      while (attachments.Count > 0 && attachments[attachments.Count - 1].Id > mark)
        Detach(attachments[attachments.Count - 1]);
    }

    internal void DetachAll() => DetachSince(0);

    private Attachment Find(IObservableResource resource) {
      for (var i = attachments.Count - 1; i >= 0; i--)
        if (ReferenceEquals(attachments[i].Resource, resource)) return attachments[i];
      return null;
    }

    private Attachment FindOrThrow(IObservableResource resource) {
      return Find(resource) ?? throw new InvalidOperationException("The resource is not attached to the entity.");
    }
  }
}
