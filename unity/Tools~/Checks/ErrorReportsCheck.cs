// The game's errors gathered for the server's logs (Shared/Net/ErrorReports.cs):
// repeats folded into one with a count, a report every few seconds at most,
// no more than so many different errors in one, and an end to it in a run.
//
//   dotnet run --project "unity/Tools~/Checks" -- errors

using System;
using System.Collections.Generic;
using Porchlight.Net;
using Json = Porchlight.Core.Json;

static class ErrorReportsCheck
{
    public static int Run()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) fails.Add(what);
        }
        var client = new Dictionary<string, object> { ["platform"] = "web", ["device"] = "abc" };

        var r = new ErrorReports();
        Expect(r.Take(0, client, null) == null, "nothing to report: no report");

        // The same exception every frame for a second: one error, counted.
        for (int i = 0; i < 60; i++)
            r.Add("exception", "NullReferenceException: x", "UnityEngine.Debug:LogException (System.Exception)\nPorchlight.App.ExploreView:Join ()\nPorchlight.App.PorchlightApp:Update ()");
        r.Add("exception", "NullReferenceException: x", "UnityEngine.Debug:LogException (System.Exception)\nPorchlight.App.Trains:Ride ()");
        Expect(r.Waiting == 2, "repeats of one error fold into one; the same message from elsewhere is its own");
        string body = r.Take(10_000, client, "5Di89XhEO");
        var json = Json.Parse(body);
        var errors = Json.Arr(json, "errors");
        Expect(errors.Count == 2 && Json.Num(errors[0], "count") == 60 && Json.Num(errors[1], "count") == 1, "the report carries each error once, with how many times");
        Expect(Json.Str(json, "room") == "5Di89XhEO" && Json.Str(Json.Obj(json, "client"), "device") == "abc", "with the room and what it's played on");
        Expect(r.Waiting == 0, "and the next starts empty");

        // The web build's exceptions carry no stack: the part of the frame the game says it was in tells them apart (#40).
        var w = new ErrorReports();
        for (int i = 0; i < 5; i++) w.Add("exception", "NullReferenceException: y", "UnityEngine.Bindings.ThrowHelper.ThrowNullReferenceException (System.Object obj)", "frame:players");
        w.Add("exception", "NullReferenceException: y", "UnityEngine.Bindings.ThrowHelper.ThrowNullReferenceException (System.Object obj)", "county:trains");
        var wj = Json.Arr(Json.Parse(w.Take(10_000, client, null)), "errors");
        Expect(wj.Count == 2 && Json.Str(wj[0], "where") == "frame:players" && Json.Num(wj[0], "count") == 5 && Json.Str(wj[1], "where") == "county:trains",
            "one stackless exception from two parts of the frame is two errors, each saying where");

        // Too soon after the last: it waits, then goes.
        r.Add("error", "a", "");
        Expect(r.Take(12_000, client, null) == null, "a report waits out the interval since the last");
        Expect(r.Take(15_000, client, null) != null, "then goes");

        // A flood of different errors: capped, and the rest said.
        for (int i = 0; i < ErrorReports.MAX_ERRORS + 7; i++) r.Add("error", $"e{i}", "");
        json = Json.Parse(r.Take(30_000, client, null));
        Expect(Json.Arr(json, "errors").Count == ErrorReports.MAX_ERRORS && Json.Num(json, "dropped") == 7, "no more than so many different errors in a report, and how many didn't fit");

        // A long message is cut short.
        r.Add("error", new string('m', 5000), new string('s', 9000));
        json = Json.Parse(r.Take(40_000, client, null));
        Expect(Json.Str(Json.Arr(json, "errors")[0], "message").Length == 500 && Json.Str(Json.Arr(json, "errors")[0], "stack").Length == 1500, "a long message and stack are cut short");

        // A run sends so many reports and then stops.
        var many = new ErrorReports();
        int sent = 0;
        for (int i = 0; i < ErrorReports.MAX_REPORTS + 10; i++)
        {
            many.Add("error", $"e{i}", "");
            if (many.Take(i * ErrorReports.INTERVAL_MS, client, null) != null) sent++;
        }
        Expect(sent == ErrorReports.MAX_REPORTS, $"a run sends at most {ErrorReports.MAX_REPORTS} reports ({sent})");
        many.Add("error", "late", "");
        Expect(many.Waiting == 0, "and gathers nothing after");

        // From many threads at once: nothing lost or doubled.
        var t = new ErrorReports();
        System.Threading.Tasks.Parallel.For(0, 8, k => { for (int i = 0; i < 1000; i++) t.Add("error", $"t{i % 3}", ""); });
        double total = 0;
        foreach (var e in Json.Arr(Json.Parse(t.Take(0, client, null)), "errors")) total += Json.Num(e, "count");
        Expect(total == 8000, $"errors from many threads at once are all counted ({total})");

        Console.WriteLine(fails.Count == 0 ? "error reports: ok" : $"error reports: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}
