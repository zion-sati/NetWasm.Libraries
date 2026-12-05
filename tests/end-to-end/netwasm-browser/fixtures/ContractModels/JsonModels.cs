// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using NetWasm.Browser;

namespace ContractModels
{
    public enum Mood
    {
        Calm = 0,
        Happy = 2,
    }

    public sealed class Person
    {
        public Person(string name, int age)
        {
            Name = name;
            Age = age;
        }

        public string Name { get; }

        public int Age { get; }
    }

    public struct Point
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    public sealed class Note
    {
        public string Title { get; set; } = "";

        public bool Done { get; set; }

        public int Priority { get; set; } = 3;

        public string[]? Tags { get; set; } = Array.Empty<string>();

        public Mood Mood { get; set; }

        public Mood? LastMood { get; set; }

        public double? Score { get; set; }

        public bool? Pinned { get; set; }

        public long Big { get; set; }

        public decimal Price { get; set; }

        public DateTime? Due { get; set; }

        public DateTimeOffset Created { get; set; }

        public Guid Id { get; set; }

        public TimeSpan Duration { get; set; }

        public Person? Author { get; set; }

        public Point Origin { get; set; }

        public Dictionary<string, int>? Counts { get; set; }

        public List<Point> Path { get; set; } = new List<Point>();

        public IReadOnlyList<string>? Aliases { get; set; }

        [JsonPropertyName("x-ref")]
        public string? Reference { get; set; }

        [JsonIgnore]
        public string Secret { get; set; } = "hidden";

        public string Computed => Title + "!";
    }

    /// <summary>Values that JavaScript coerces or formats in its own way.</summary>
    public sealed class Edge
    {
        public string? Text { get; set; }

        public double Number { get; set; }

        public double? Nullable { get; set; }

        public Dictionary<string, int>? Map { get; set; }

        public double[]? Numbers { get; set; }
    }

    [BrowserJsonOptions(PropertyNaming = BrowserJsonNaming.CamelCase)]
    [BrowserJsonSerializable(typeof(Edge))]
    [BrowserJsonSerializable(typeof(Note))]
    [BrowserJsonSerializable(typeof(Note[]))]
    [BrowserJsonSerializable(typeof(List<Person?>))]
    [BrowserJsonSerializable(typeof(Dictionary<string, Point>))]
    [BrowserJsonSerializable(typeof(int[]?[]))]
    [BrowserJsonSerializable(typeof(string), TypeInfoPropertyName = "Text")]
    public partial class ModelJson
    {
    }

    /// <summary>Checks that must pass with the browser's JSON (in the suites) and with System.Text.Json (on .NET).</summary>
    public static class ModelChecks
    {
        public const string Full = "{\"title\":\"Buy milk é\",\"done\":true,\"priority\":1,\"tags\":[\"a\",\"b\"],\"mood\":2,\"lastMood\":null,"
            + "\"score\":4.5,\"pinned\":false,\"big\":9007199254740991,\"price\":12.5,\"due\":\"2026-11-27T10:00:00Z\","
            + "\"created\":\"2026-11-27T10:00:00+10:00\",\"id\":\"0f8fad5b-d9cb-469f-a165-70867728950e\",\"duration\":\"1.02:03:04\","
            + "\"author\":{\"name\":\"Ann\",\"age\":30},\"origin\":{\"x\":-1,\"y\":2},\"counts\":{\"x\":1,\"y\":2},\"path\":[{\"x\":1,\"y\":1}],"
            + "\"aliases\":[\"m\"],\"x-ref\":\"r1\",\"secret\":\"leak\",\"computed\":\"ignored\",\"extra\":{\"deep\":[1,2]}}";

        public const string Empty = "{\"title\":\"\",\"done\":false,\"priority\":3,\"tags\":[],\"mood\":0,\"lastMood\":null,\"score\":null,"
            + "\"pinned\":null,\"big\":0,\"price\":0,\"due\":null,\"created\":\"0001-01-01T00:00:00.0000000+00:00\","
            + "\"id\":\"00000000-0000-0000-0000-000000000000\",\"duration\":\"00:00:00\",\"author\":null,\"origin\":{\"x\":0,\"y\":0},"
            + "\"counts\":null,\"path\":[],\"aliases\":null,\"x-ref\":null,\"computed\":\"!\"}";

        public static void Run(Action<bool, string> check)
        {
            var json = ModelJson.Default;
            var note = BrowserJson.Parse(Full, json.Note);
            check(note.Title == "Buy milk é" && note.Done && note.Priority == 1, "strings, booleans, numbers");
            check(note.Tags != null && note.Tags.Length == 2 && note.Tags[1] == "b", "string array");
            check(note.Mood == Mood.Happy && note.LastMood == null, "enum and nullable enum");
            check(note.Score == 4.5 && note.Pinned == false, "nullable number and boolean");
            check(note.Big == 9007199254740991L && note.Price == 12.5m, "long and decimal");
            check(note.Due == new DateTime(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc) && note.Due.Value.Kind == DateTimeKind.Utc, "DateTime");
            check(note.Created.Offset == TimeSpan.FromHours(10) && note.Created.Hour == 10, "DateTimeOffset");
            check(note.Id == new Guid("0f8fad5b-d9cb-469f-a165-70867728950e") && note.Duration == new TimeSpan(1, 2, 3, 4), "Guid and TimeSpan");
            check(note.Author != null && note.Author.Name == "Ann" && note.Author.Age == 30, "positional constructor");
            check(note.Origin.X == -1 && note.Origin.Y == 2 && note.Path.Count == 1 && note.Path[0].Y == 1, "structs and lists");
            check(note.Counts != null && note.Counts.Count == 2 && note.Counts["y"] == 2, "dictionary");
            check(note.Aliases != null && note.Aliases.Count == 1 && note.Reference == "r1", "interface list and JSON name");
            check(note.Secret == "hidden", "[JsonIgnore] is not read");

            var again = BrowserJson.Stringify(note, json.Note);
            var twice = BrowserJson.Stringify(BrowserJson.Parse(again, json.Note), json.Note);
            check(again == twice, "round trip is stable: " + again);
            check(again.Contains("\"secret\"") == false && again.Contains("\"computed\":\"Buy milk é!\""), "write skips ignored, keeps read-only");

            check(BrowserJson.Stringify(new Note(), json.Note) == Empty, "defaults written: " + BrowserJson.Stringify(new Note(), json.Note));

            var partial = BrowserJson.Parse("{\"title\":\"x\",\"unknown\":1}", json.Note);
            check(partial.Priority == 3 && partial.Tags != null && partial.Tags.Length == 0 && partial.Path.Count == 0, "missing keeps defaults");
            var nulls = BrowserJson.Parse("{\"tags\":null,\"author\":null,\"due\":null}", json.Note);
            check(nulls.Tags == null && nulls.Author == null && nulls.Due == null, "explicit nulls");

            var people = BrowserJson.Parse("[{\"name\":\"Ann\",\"age\":30},null]", json.ListPerson);
            check(people.Count == 2 && people[0]!.Name == "Ann" && people[1] == null, "list with null");
            check(BrowserJson.Stringify(people, json.ListPerson) == "[{\"name\":\"Ann\",\"age\":30},null]", "list written");
            var points = BrowserJson.Parse("{\"a\":{\"x\":1,\"y\":2}}", json.DictionaryStringPoint);
            check(points["a"].Y == 2 && BrowserJson.Stringify(points, json.DictionaryStringPoint) == "{\"a\":{\"x\":1,\"y\":2}}", "dictionary root");
            var jagged = BrowserJson.Parse("[[1,2],[],null]", json.Int32ArrayArray);
            check(jagged.Length == 3 && jagged[0]![1] == 2 && jagged[1]!.Length == 0 && jagged[2] == null, "jagged array");
            check(BrowserJson.Stringify(jagged, json.Int32ArrayArray) == "[[1,2],[],null]", "jagged array written");
            check(BrowserJson.Parse("\"a\\\"b\"", json.Text) == "a\"b" && BrowserJson.Stringify("a\"b", json.Text) == "\"a\\\"b\"", "string root");
            check(BrowserJson.Parse("null", json.Note) == null && BrowserJson.Parse("[]", json.NoteArray).Length == 0, "null and empty roots");

            // The browser is the reference: JSON.parse plus json.mjs's coercions, and JSON.stringify's output, with
            // the values below taken from a JavaScript engine.
            var edge = BrowserJson.Parse("{\"text\":12.50,\"number\":-0,\"map\":{\"b\":1,\"10\":2,\"2\":3,\"a\":4,\"b\":5},\"nullable\":\"0x10\"}", json.Edge);
            check(edge.Text == "12.5", "a number read into a string is String(number): " + edge.Text);
            check(edge.Map != null && string.Join(",", edge.Map.Keys) == "2,10,b,a" && edge.Map["b"] == 5, "map keys in JavaScript order, last duplicate wins");
            check(edge.Nullable == 16, "a nullable number is Number(value)");
            check(BrowserJson.Parse("{\"text\":[1,null,[2,3]]}", json.Edge).Text == "1,,2,3", "an array read into a string is String(array)");
            check(BrowserJson.Parse("{\"text\":{\"a\":1}}", json.Edge).Text == "[object Object]", "an object read into a string");
            check(BrowserJson.Parse("{\"text\":true,\"nullable\":\"\"}", json.Edge).Text == "true", "a boolean read into a string");
            check(BrowserJson.Parse("{\"nullable\":\"\"}", json.Edge).Nullable == 0, "Number(\"\") is 0");
            var numbers = new Edge { Numbers = new[] { 1e21, 1e-7, 1.2345678901234568E+20, 0.000001, -0.0, double.NaN, 5e-324, 1.5e300, 0.1, 100, double.MaxValue, 9007199254740994 } };
            var written = BrowserJson.Stringify(numbers, json.Edge);
            check(written.Contains("\"numbers\":[1e+21,1e-7,123456789012345680000,0.000001,0,null,5e-324,1.5e+300,0.1,100,1.7976931348623157e+308,9007199254740994]"),
                "numbers written as JSON.stringify writes them: " + written);
            var text = BrowserJson.Stringify(new Edge { Text = "a\"\\\b\f\n\r\t\u0001\u2028\u00e9\ud83d\ude00" }, json.Edge);
            check(text.StartsWith("{\"text\":\"a\\\"\\\\\\b\\f\\n\\r\\t\\u0001\u2028\u00e9\ud83d\ude00\",", StringComparison.Ordinal),
                "strings escaped as JSON.stringify escapes them: " + text);
            var map = BrowserJson.Stringify(new Edge { Map = new Dictionary<string, int> { ["b"] = 1, ["10"] = 2, ["2"] = 3 } }, json.Edge);
            check(map.Contains("\"map\":{\"2\":3,\"10\":2,\"b\":1}"), "map keys written in JavaScript order: " + map);

            try
            {
                BrowserJson.Parse("{\"title\":", json.Note);
                check(false, "invalid JSON: no exception");
            }
            catch (BrowserException e)
            {
                check(e.Error == BrowserError.Syntax, "invalid JSON is a syntax error");
            }
        }
    }
}
