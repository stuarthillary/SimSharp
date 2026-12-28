#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion


using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SimSharp.Models;

namespace SimSharp.Studio {
  /// <summary>
  /// Usage: SimSharp.Studio [--model file.json] [--port 5180]
  /// </summary>
  public static class Program {
    public static int Main(string[] args) {
      var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
      var port = builder.Configuration.GetValue("port", 5180);
      // only a file that was chosen by the user can be changed, and not the example
      var canSave = builder.Configuration["model"] != null;
      var modelFile = Path.GetFullPath(builder.Configuration["model"] ?? Path.Combine(AppContext.BaseDirectory, "Models", "Workshop.json"));
      if (!File.Exists(modelFile)) {
        if (!canSave || !Directory.Exists(Path.GetDirectoryName(modelFile))) {
          Console.Error.WriteLine("The model " + modelFile + " does not exist.");
          return 1;
        }
        Console.WriteLine("The model " + modelFile + " does not exist yet, it is created when it is saved.");
      }

      // This is a local application, neither other computers nor other web sites can use it
      builder.WebHost.ConfigureKestrel(x => x.ListenLocalhost(port));
      builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1;[::1]";
      builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

      var app = builder.Build();
      var runs = new RunStore();
      app.UseDefaultFiles();
      app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = x => x.Context.Response.Headers.CacheControl = "no-cache" });

      app.MapGet("/api/model", () => Results.Ok(new { FileName = Path.GetFileName(modelFile), CanSave = canSave, Text = ReadFile(modelFile) }));
      app.MapPut("/api/model", (HttpRequest request) => ReadModel(request, model => {
        if (!canSave) return Results.StatusCode(StatusCodes.Status403Forbidden);
        try {
          model.Save(modelFile);
        } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
          return Problems(StatusCodes.Status500InternalServerError, "The model cannot be saved: " + e.Message);
        }
        return Results.Ok(new { });
      }));
      // The model may be incomplete. It is returned with all default values
      app.MapPost("/api/check", (HttpRequest request) => ReadModel(request, model
        => Results.Ok(new { Model = JsonNode.Parse(model.ToJson()), Problems = ModelValidator.Validate(model) })));
      app.MapPost("/api/runs", (HttpRequest request) => ReadModel(request, model => CreateRun(model, runs)));
      app.MapPost("/api/runs/{id}/advance", (string id, double until) => Continue(runs, id, x => x.AdvanceTo(until), app.Logger));
      app.MapPost("/api/runs/{id}/fast-forward", (string id) => Continue(runs, id, x => x.FastForward(), app.Logger));
      app.MapPost("/api/runs/{id}/settings", (string id, HttpRequest request) => ReadModel(request, model => Continue(runs, id, x => x.ChangeSettings(model), app.Logger)));
      app.MapPost("/api/runs/{id}/step", (string id, int count = 1) => Continue(runs, id, x => x.Step(Math.Max(1, count)), app.Logger));

      app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine("Open http://localhost:" + port + " to edit and play " + modelFile));
      app.Run();
      return 0;
    }

    private static async Task<IResult> ReadModel(HttpRequest request, Func<SimulationModel, IResult> use) {
      // other web sites cannot send this type without permission
      if (!request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
      SimulationModel model;
      using (var reader = new StreamReader(request.Body)) {
        try {
          model = SimulationModel.FromJson(await reader.ReadToEndAsync());
        } catch (JsonException e) {
          return Problems(StatusCodes.Status400BadRequest, "The model cannot be read: " + e.Message);
        }
      }
      return use(model);
    }

    private static string ReadFile(string modelFile) => File.Exists(modelFile)
      ? File.ReadAllText(modelFile)
      : new SimulationModel { Name = Path.GetFileNameWithoutExtension(modelFile), Run = { Duration = 1000 } }.ToJson();

    private static IResult CreateRun(SimulationModel model, RunStore runs) {
      try {
        var live = new LiveRun(model);
        return Results.Ok(new { Id = runs.Add(live), live.Run.WarmUpEnd, live.Run.End, States = live.InitialStates, Results = live.Run.GetResults() });
      } catch (ModelValidationException e) {
        return Problems(e);
      }
    }

    private static IResult Continue(RunStore runs, string id, Func<LiveRun, IReadOnlyList<LiveState>> simulate, ILogger logger) {
      var live = runs.Find(id);
      if (live == null) return Problems(StatusCodes.Status404NotFound, "This run does not exist anymore. Please restart it.");
      lock (live) {
        try {
          var states = simulate(live);
          return Results.Ok(new { live.Run.Now, live.Run.End, live.Run.IsFinished, States = states, Results = live.Run.GetResults() });
        } catch (ModelValidationException e) {
          return Problems(e); // it continues with the previous settings
        } catch (Exception e) {
          logger.LogError(e, "The simulation has failed.");
          return Problems(StatusCodes.Status500InternalServerError, "The simulation has failed: " + e.Message);
        }
      }
    }

    private static IResult Problems(ModelValidationException e) => Results.Json(new { e.Problems }, statusCode: StatusCodes.Status400BadRequest);
    // the same format as that of ModelProblem
    private static IResult Problems(int status, string message)
      => Results.Json(new { Problems = new[] { new { ElementId = (string)null, Message = message } } }, statusCode: status);
  }
}
