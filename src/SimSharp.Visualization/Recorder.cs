#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SimSharp.Visualization {
  /// <summary>
  /// Records how the state of a model changes over time, so that it can be replayed.
  /// </summary>
  /// <remarks>
  /// The recorder only observes. It does not add events to the simulation and thus does not affect
  /// the results. Processes do not need to be aware of it, but should be given a <see cref="Process.Name"/>.
  /// If a process represents an object of the model, that object should be its <see cref="Process.Subject"/>.
  /// 
  /// States and values that exist for no simulation time are not recorded. The recorder cannot be used
  /// anymore after the simulation has been reset.
  /// </remarks>
  public sealed class Recorder : IDisposable {
    private class Description {
      public string Name;
      public Func<object, bool> Matches;
      public Func<object, object> GetValue;
      public bool IsObservable;
    }

    private static readonly object NullItem = new object(); // stores may be created with null

    private readonly Simulation env;
    private readonly List<Track> tracks = new List<Track>();
    private readonly List<Action> unsubscribe = new List<Action>();
    // does not keep processes alive that have ended
    private readonly ConditionalWeakTable<object, Entity> entities = new ConditionalWeakTable<object, Entity>();
    private int lastEntityId;
    private readonly List<Action<SimTime>> probes = new List<Action<SimTime>>();
    private readonly List<Description> descriptions = new List<Description>();
    // entities that are currently part of any track and have properties that must be polled
    private readonly Dictionary<Entity, object> polled = new Dictionary<Entity, object>();
    // entities that are currently part of any track and announce changes, with the action to unsubscribe from them
    private readonly Dictionary<Entity, Action> observed = new Dictionary<Entity, Action>();
    // those that have joined or announced a change since the last sample
    private Dictionary<Entity, object> changed = new Dictionary<Entity, object>();
    private bool isSampling;
    private SimTime lastTime;

    public IReadOnlyList<Track> Tracks { get { return tracks; } }

    internal Simulation Environment { get { return env; } }

    /// <summary>
    /// The time at which the first track was added.
    /// </summary>
    internal SimTime StartTime { get; private set; }

    public Recorder(Simulation env) {
      this.env = env ?? throw new ArgumentNullException(nameof(env));
      lastTime = env.NowT;
      void OnRunFinished(object sender, EventArgs e) => Sample();
      env.RunFinished += OnRunFinished;
      unsubscribe.Add(() => env.RunFinished -= OnRunFinished);
    }

    #region Resources, containers and stores
    /// <summary>
    /// Records the state of a resource from now on.
    /// </summary>
    /// <param name="name">The unique name under which the resource is displayed.</param>
    /// <param name="resource">The resource, it must belong to the simulation of this recorder.</param>
    public StateTrack Track(string name, IObservableResource resource) {
      if (resource == null) throw new ArgumentNullException(nameof(resource));
      if (resource is ResourcePool pool) return Track(name, pool, null);
      return Observe(new StateTrack(name, TrackKind.Resource, resource.Capacity), resource, null);
    }

    /// <summary>
    /// Records the state of a pool from now on, including which resource is used by whom.
    /// </summary>
    /// <param name="name">The unique name under which the pool is displayed.</param>
    /// <param name="pool">The pool, it must belong to the simulation of this recorder.</param>
    /// <param name="label">Describes a resource of the pool, defaults to <see cref="object.ToString"/>.
    /// It is only called when a resource is observed for the first time by this recorder.</param>
    public StateTrack Track(string name, ResourcePool pool, Func<object, string> label = null) {
      if (pool == null) throw new ArgumentNullException(nameof(pool));
      return Observe(new StateTrack(name, TrackKind.ResourcePool, pool.Capacity), pool, label);
    }

    /// <summary>
    /// Records the state of a store from now on.
    /// </summary>
    /// <param name="name">The unique name under which the store is displayed.</param>
    /// <param name="store">The store, it must belong to the simulation of this recorder.</param>
    /// <param name="label">Describes an item of the store, defaults to <see cref="object.ToString"/>.
    /// It is only called when an item is observed for the first time by this recorder.</param>
    public StateTrack Track(string name, IObservableStore store, Func<object, string> label = null) {
      if (store == null) throw new ArgumentNullException(nameof(store));
      return Observe(new StateTrack(name, TrackKind.Store, store.Capacity), store, label);
    }

    /// <summary>
    /// Records the state of a container from now on.
    /// </summary>
    /// <param name="name">The unique name under which the container is displayed.</param>
    /// <param name="container">The container, it must belong to the simulation of this recorder.</param>
    public StateTrack Track(string name, Container container) {
      if (container == null) throw new ArgumentNullException(nameof(container));
      var track = Observe(new StateTrack(name, TrackKind.Container, container.Capacity), container, null);
      void OnLevelChanged(object sender, EventArgs e) => track.Level.Record(GetTime(), container.Level);
      track.Level.Record(GetTime(), container.Level);
      container.LevelChanged += OnLevelChanged;
      unsubscribe.Add(() => container.LevelChanged -= OnLevelChanged);
      return track;
    }

    private StateTrack Observe(StateTrack track, IObservableState source, Func<object, string> label) {
      AddTrack(track);
      void OnChanged(object sender, StateChange change) => Apply(track, change, label);
      foreach (var change in source.CurrentState) Apply(track, change, label);
      source.Changed += OnChanged;
      unsubscribe.Add(() => source.Changed -= OnChanged);
      return track;
    }

    private void Apply(StateTrack track, StateChange change, Func<object, string> label) {
      var time = GetTime();
      if (change.IsJoin) {
        var isItem = change.List == StateList.Items;
        var key = isItem ? change.Item ?? NullItem : GetOwner(change.Item);
        var entity = GetEntity(key, isItem ? label : null);
        var assigned = track.Kind == TrackKind.ResourcePool && change.List == StateList.Active
          ? GetEntity(((Request)change.Item).Value ?? NullItem, label) : null;
        track.Join(change, time, entity, assigned);
        entity.Presence++;
        if (entity.Presence == 1 && descriptions.Count > 0) StartObserving(entity, key);
      } else {
        var entity = track.Leave(change, time);
        if (entity == null) return;
        entity.Presence--;
        if (entity.Presence == 0 && descriptions.Count > 0) StopObserving(entity);
      }
    }

    private void StartObserving(Entity entity, object source) {
      if (descriptions.Any(x => !x.IsObservable && x.Matches(source))) polled.Add(entity, source);
      if (descriptions.Any(x => x.IsObservable && x.Matches(source))) {
        var notifier = (INotifyPropertyChanged)source;
        // the value is read later, because only the last one at a certain time is of interest
        void OnPropertyChanged(object sender, PropertyChangedEventArgs e) => changed[entity] = source;
        notifier.PropertyChanged += OnPropertyChanged;
        observed.Add(entity, () => notifier.PropertyChanged -= OnPropertyChanged);
        changed[entity] = source;
      }
    }

    private void StopObserving(Entity entity) {
      polled.Remove(entity);
      if (!observed.TryGetValue(entity, out var unsubscribe)) return;
      unsubscribe();
      observed.Remove(entity);
      changed.Remove(entity);
    }

    private static object GetOwner(object @event) {
      Process owner;
      switch (@event) {
        case Request x: owner = x.Owner; break;
        case StoreGet x: owner = x.Owner; break;
        case StorePut x: owner = x.Owner; break;
        case ContainerGet x: owner = x.Owner; break;
        case ContainerPut x: owner = x.Owner; break;
        default: owner = null; break;
      }
      // events that were created outside of a process do not have an owner
      return owner?.Subject ?? owner ?? @event;
    }

    private Entity GetEntity(object key, Func<object, string> label) {
      if (entities.TryGetValue(key, out var entity)) return entity;
      string text;
      if (key == NullItem) text = "null";
      else if (label != null) text = label(key);
      else if (key is Process process) text = process.Name;
      else text = key is Event ? null : key.ToString();
      lastEntityId++;
      entity = new Entity(lastEntityId, string.IsNullOrEmpty(text) ? "#" + lastEntityId : text);
      entities.Add(key, entity);
      return entity;
    }
    #endregion

    #region Values
    /// <summary>
    /// Records any value of the model from now on, e.g., a property.
    /// </summary>
    /// <remarks>
    /// The value is read whenever the clock is about to advance. It should only depend on the state of the
    /// model and not on the current time. Use a <see cref="Movement"/> for a position that changes continuously.
    /// </remarks>
    /// <param name="name">The unique name under which the value is displayed.</param>
    /// <param name="getValue">Reads the value, it must not affect the simulation.</param>
    public ValueTrack<T> Track<T>(string name, Func<T> getValue) {
      if (getValue == null) throw new ArgumentNullException(nameof(getValue));
      var track = new ValueTrack<T>(name);
      AddTrack(track);
      track.Series.Record(GetTime(), getValue());
      probes.Add(time => track.Series.Record(time, getValue()));
      StartSampling();
      return track;
    }

    /// <summary>
    /// Records every sample that is added to a monitor from now on.
    /// </summary>
    /// <param name="name">The unique name under which the monitor is displayed.</param>
    /// <param name="monitor">The monitor, it must belong to the simulation of this recorder.</param>
    public SampleTrack Track(string name, ISampleMonitor monitor) {
      if (monitor == null) throw new ArgumentNullException(nameof(monitor));
      var track = new SampleTrack(name);
      AddTrack(track);
      void OnUpdated(object sender, EventArgs e) => track.Add(GetTime(), monitor.Last);
      monitor.Updated += OnUpdated;
      unsubscribe.Add(() => monitor.Updated -= OnUpdated);
      return track;
    }

    /// <summary>
    /// Records the value of a monitor whenever it is updated. There is no value while it is not active.
    /// </summary>
    /// <param name="name">The unique name under which the monitor is displayed.</param>
    /// <param name="monitor">The monitor, it must belong to the simulation of this recorder.</param>
    public ValueTrack<double> Track(string name, INumericMonitor monitor) {
      if (monitor == null) throw new ArgumentNullException(nameof(monitor));
      var track = new ValueTrack<double>(name);
      AddTrack(track);
      void OnUpdated(object sender, EventArgs e) => track.Series.Record(GetTime(), monitor.Active ? monitor.Last : double.NaN);
      // the statistics of the monitor also start with the first value
      if (!(monitor is TimeSeriesMonitor timeSeries) || timeSeries.HasValue) OnUpdated(monitor, EventArgs.Empty);
      monitor.Updated += OnUpdated;
      unsubscribe.Add(() => monitor.Updated -= OnUpdated);
      return track;
    }

    /// <summary>
    /// Records a property of all entities of a certain type while they are part of any track. An entity is an
    /// item of a store, a resource of a pool, or the <see cref="Process.Subject"/> of a process.
    /// </summary>
    /// <remarks>
    /// This has to be called before the first track is added. The property of each entity that is part of
    /// a track is read whenever the clock is about to advance. For a large number of entities, use
    /// <see cref="DescribeObservable{T}(Func{T, object}, string)"/>.
    /// </remarks>
    /// <param name="getValue">Reads the property, it must not affect the simulation.</param>
    /// <param name="name">The name of the property.</param>
    public void Describe<T>(Func<T, object> getValue, string name) {
      AddDescription(getValue, name, false);
    }

    /// <summary>
    /// Records a property like <see cref="Describe{T}(Func{T, object}, string)"/>, but only reads it after the entity
    /// has raised <see cref="INotifyPropertyChanged.PropertyChanged"/>.
    /// </summary>
    /// <remarks>
    /// The effort depends on the number of changes and not on the number of entities. However, changes that are not
    /// announced are missed, e.g., those of a property that is calculated from others. The event may be raised
    /// for any property, the given name does not have to match. This has to be called before the first track is added.
    /// </remarks>
    /// <param name="getValue">Reads the property, it must not affect the simulation.</param>
    /// <param name="name">The name of the property.</param>
    public void DescribeObservable<T>(Func<T, object> getValue, string name) where T : INotifyPropertyChanged {
      AddDescription(getValue, name, true);
    }

    private void AddDescription<T>(Func<T, object> getValue, string name, bool isObservable) {
      if (getValue == null) throw new ArgumentNullException(nameof(getValue));
      if (string.IsNullOrEmpty(name)) throw new ArgumentException("A name is required.", nameof(name));
      if (tracks.Count > 0) throw new InvalidOperationException("Entities have to be described before the first track is added.");
      descriptions.Add(new Description { Name = name, Matches = x => x is T, GetValue = x => getValue((T)x), IsObservable = isObservable });
      StartSampling();
    }

    private void StartSampling() {
      if (isSampling) return;
      isSampling = true;
      void OnSample(object sender, EventArgs e) => Sample();
      env.ClockAdvancing += OnSample;
      unsubscribe.Add(() => {
        env.ClockAdvancing -= OnSample;
        isSampling = false;
        probes.Clear();
        polled.Clear();
        foreach (var entity in observed.Keys.ToList()) StopObserving(entity);
      });
    }

    private void Sample() {
      var time = GetTime();
      foreach (var probe in probes) probe(time);
      foreach (var entity in polled) RecordProperties(entity.Key, entity.Value, time, false);
      if (changed.Count > 0) {
        var entities = changed;
        changed = new Dictionary<Entity, object>(); // reading a property may announce a change
        foreach (var entity in entities) RecordProperties(entity.Key, entity.Value, time, true);
      }
    }

    private void RecordProperties(Entity entity, object source, SimTime time, bool isObservable) {
      foreach (var description in descriptions)
        if (description.IsObservable == isObservable && description.Matches(source))
          entity.Record(description.Name, time, description.GetValue(source));
    }
    #endregion

    private void AddTrack(Track track) {
      if (tracks.Count == 0) StartTime = GetTime();
      if (string.IsNullOrEmpty(track.Name)) throw new ArgumentException("A name is required.", "name");
      if (tracks.Any(x => x.Name == track.Name)) throw new ArgumentException("There is already a track with the name " + track.Name + ".", "name");
      tracks.Add(track);
    }

    private SimTime GetTime() {
      var time = env.NowT;
      if (time < lastTime) throw new InvalidOperationException("The simulation was reset, a new recorder has to be used.");
      lastTime = time;
      return time;
    }

    /// <summary>
    /// Writes a self-contained HTML page that replays the recording up to the current simulation time.
    /// </summary>
    /// <param name="path">The file to write, an existing file is overwritten.</param>
    /// <param name="title">The title of the page.</param>
    /// <param name="scene">A drawing of the model. If it is not given, only the contents of the tracks are listed.</param>
    /// <param name="dashboard">Charts and tables that are displayed below the drawing.</param>
    public void SaveHtml(string path, string title = "Sim# replay", Scene scene = null, Dashboard dashboard = null) {
      scene?.Validate(tracks); // before the file is overwritten
      dashboard?.Validate(tracks);
      using (var writer = new StreamWriter(path)) WriteHtml(writer, title, scene, dashboard);
    }

    /// <summary>
    /// Writes a self-contained HTML page that replays the recording up to the current simulation time.
    /// </summary>
    /// <param name="writer">The target.</param>
    /// <param name="title">The title of the page.</param>
    /// <param name="scene">A drawing of the model. If it is not given, only the contents of the tracks are listed.</param>
    /// <param name="dashboard">Charts and tables that are displayed below the drawing.</param>
    public void WriteHtml(TextWriter writer, string title = "Sim# replay", Scene scene = null, Dashboard dashboard = null) {
      if (writer == null) throw new ArgumentNullException(nameof(writer));
      scene?.Validate(tracks);
      dashboard?.Validate(tracks);
      Update();
      HtmlPlayer.Write(writer, this, title, scene, dashboard);
    }

    /// <summary>
    /// Reads the values and properties at the current time. This is only necessary for accessing the tracks
    /// during a run. It is done automatically at the end of a run and before writing the recording.
    /// </summary>
    public void Update() {
      Sample();
    }

    /// <summary>
    /// Stops recording. The recorded tracks remain available.
    /// </summary>
    public void Dispose() {
      if (env.NowT >= lastTime) Sample(); // unless the simulation was reset
      foreach (var action in unsubscribe) action();
      unsubscribe.Clear();
    }
  }
}
