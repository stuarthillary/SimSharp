#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp.Processes {
  /// <summary>
  /// Requests and releases a resource on behalf of an entity, independent of the type of the resource.
  /// </summary>
  /// <typeparam name="T">The type of the entities.</typeparam>
  public interface IResourceAdapter<in T> {
    IObservableResource Resource { get; }
    /// <summary>
    /// Creates a new request. This is called from the process of the entity, and again
    /// whenever the entity has lost the resource and tries to get it back.
    /// </summary>
    /// <param name="entity">The entity that needs the resource.</param>
    /// <param name="preempted">The request that was preempted if the entity has lost the resource, otherwise null.</param>
    Request Request(T entity, Request preempted);
    /// <summary>
    /// Returns the resource, or cancels the request if it is still waiting.
    /// </summary>
    void Release(Request request);
  }

  /// <summary>
  /// Creates the adapters for the resources of Sim#.
  /// </summary>
  public static class ResourceAdapter {
    public static IResourceAdapter<T> For<T>(Resource resource) {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      return new Adapter<T>(resource, (_, __) => resource.Request(), x => resource.Release(x));
    }

    /// <param name="priority">The priority of an entity (smaller value = higher priority), defaults to 1.</param>
    public static IResourceAdapter<T> For<T>(PriorityResource resource, Func<T, double> priority = null) {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      return new Adapter<T>(resource, (x, _) => resource.Request(priority?.Invoke(x) ?? 1), x => resource.Release(x));
    }

    /// <param name="priority">The priority of an entity (smaller value = higher priority), defaults to 1.</param>
    /// <param name="preempt">Whether an entity may take the resource from a less important one.</param>
    public static IResourceAdapter<T> For<T>(PreemptiveResource resource, Func<T, double> priority = null, bool preempt = false) {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      return new Adapter<T>(resource, (x, preempted) => preempted == null
        ? resource.Request(priority?.Invoke(x) ?? 1, preempt)
        : resource.Request(priority?.Invoke(x) ?? 1, preempt, (PreemptiveRequest)preempted), x => resource.Release((PreemptiveRequest)x));
    }

    /// <param name="filter">Whether an entity can use a certain resource of the pool, defaults to all.</param>
    public static IResourceAdapter<T> For<T>(ResourcePool resource, Func<T, object, bool> filter = null) {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      return new Adapter<T>(resource, (x, _) => filter == null ? resource.Request() : resource.Request(r => filter(x, r)), x => resource.Release(x));
    }

    private sealed class Adapter<T> : IResourceAdapter<T> {
      private readonly Func<T, Request, Request> request;
      private readonly Action<Request> release;

      public IObservableResource Resource { get; }

      public Adapter(IObservableResource resource, Func<T, Request, Request> request, Action<Request> release) {
        Resource = resource;
        this.request = request;
        this.release = release;
      }

      public Request Request(T entity, Request preempted) => request(entity, preempted);
      public void Release(Request request) => release(request);
    }
  }
}
