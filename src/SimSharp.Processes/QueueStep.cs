#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SimSharp.Processes {
  /// <summary>
  /// Puts entities into a store, where they wait until another process gets them. The store defines
  /// the capacity and the order.
  /// </summary>
  /// <remarks>
  /// This is not necessary for waiting for a resource, see <see cref="Attach{T}"/>.
  /// An entity that leaves or fails while it is waiting is removed from the store. If the store contains
  /// an equal entity, that one might lose its place in the queue instead.
  /// </remarks>
  public sealed class QueueStep<T> : Step<T> {
    private readonly Store<T> store;
    private readonly StoreTickets<T> tickets;
    private readonly Func<T, double> priority;
    private readonly Step<T> whenFull;

    /// <param name="store">The store in which the entities wait.</param>
    /// <param name="priority">The priority of an entity (smaller value = higher priority), if the store uses <see cref="QueuePolicy.Priority"/>.</param>
    /// <param name="whenFull">What an entity does before it leaves the flow, because the store is full. If this is null, entities wait until there is space.</param>
    public QueueStep(Store<T> store, Func<T, double> priority = null, Step<T> whenFull = null) {
      this.store = store ?? throw new ArgumentNullException(nameof(store));
      this.priority = priority;
      this.whenFull = whenFull;
      tickets = StoreTickets<T>.For(store);
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      if (whenFull != null && store.Count >= store.Capacity) {
        foreach (var @event in whenFull.Execute(entity, context)) yield return @event;
        if (!context.IsInterrupted) context.Leave();
        yield break;
      }

      var ticket = tickets.Put(entity, priority?.Invoke(entity) ?? 1, new Event(context.Environment));
      try {
        while (!ticket.Taken.IsProcessed) {
          yield return ticket.Taken;
          if (!context.IsInterrupted) continue;
          if (!context.HandlePreemption()) yield break;
          foreach (var @event in context.Reattach()) yield return @event;
          if (context.IsInterrupted) yield break;
        }
      } finally {
        if (!ticket.Taken.IsTriggered) tickets.Remove(ticket, entity);
      }
    }
  }

  internal sealed class StoreTicket<T> {
    public StorePut<T> Put;
    public long Id;
    /// <summary>Occurs when the entity was removed from the store.</summary>
    public Event Taken;
  }

  /// <summary>
  /// Knows which item of a store belongs to which entity. This is shared by all steps that use the store,
  /// because it may contain equal entities from different steps.
  /// </summary>
  internal sealed class StoreTickets<T> {
    private static readonly ConditionalWeakTable<Store<T>, StoreTickets<T>> instances = new ConditionalWeakTable<Store<T>, StoreTickets<T>>();

    public static StoreTickets<T> For(Store<T> store) => instances.GetValue(store, x => new StoreTickets<T>(x));

    private readonly Store<T> store;
    // The store does not tell to which put an item belongs, but it reports the changes in a certain order
    private readonly Dictionary<object, StoreTicket<T>> waitingToPut = new Dictionary<object, StoreTicket<T>>();
    private readonly Dictionary<long, StoreTicket<T>> stored = new Dictionary<long, StoreTicket<T>>();
    private StoreTicket<T> entering, leaving;
    // Whether the next item is removed because of the entity that leaves
    private bool isRemoving;
    private long lastId;

    private StoreTickets(Store<T> store) {
      this.store = store;
      store.Changed += OnStoreChanged;
    }

    public StoreTicket<T> Put(T entity, double priority, Event taken) {
      var ticket = new StoreTicket<T> { Taken = taken };
      entering = ticket;
      try {
        store.Put(entity, priority);
      } finally {
        entering = null;
      }
      return ticket;
    }

    public void Remove(StoreTicket<T> ticket, T entity) {
      if (!ticket.Put.IsTriggered) {
        ticket.Put.Dispose();
        return;
      }
      // Processes that already wait are served first, they might get this entity in the last moment.
      leaving = ticket;
      try {
        store.Get(x => {
          var isSame = AreSame(x, entity);
          isRemoving |= isSame;
          return isSame;
        }).Dispose();
      } finally {
        leaving = null;
        isRemoving = false;
      }
    }

    private static bool AreSame(T x, T y) {
      return typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(x, y) : ReferenceEquals(x, y);
    }

    private void OnStoreChanged(object sender, StateChange change) {
      if (change.List == StateList.WaitingToPut) {
        if (change.IsJoin) {
          if (entering == null) return;
          entering.Put = (StorePut<T>)change.Item;
          waitingToPut.Add(change.Item, entering);
          entering = null;
        } else if (waitingToPut.TryGetValue(change.Item, out var ticket)) {
          waitingToPut.Remove(change.Item);
          if (!ticket.Put.IsTriggered) return; // it was cancelled
          ticket.Id = lastId;
          stored.Add(lastId, ticket);
        }
      } else if (change.List == StateList.Items) {
        if (change.IsJoin) {
          lastId = change.Id;
        } else if (stored.TryGetValue(change.Id, out var ticket)) {
          stored.Remove(change.Id);
          if (!isRemoving) ticket.Taken.Succeed();
          else if (ticket != leaving) {
            // An equal entity was removed, which is now represented by the item of the one that leaves
            stored.Remove(leaving.Id);
            ticket.Id = leaving.Id;
            stored.Add(ticket.Id, ticket);
          }
          isRemoving = false;
        }
      }
    }
  }
}
