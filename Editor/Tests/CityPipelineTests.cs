using NUnit.Framework;
using System;
using System.Collections.Generic;
using UnityEngine;
using BSCCityBuilder.Core;
using BSCCityBuilder.Management;
using BSCCityBuilder.Plugins;
using BSCCityBuilder.Editor.Plugins;

namespace BSCCityBuilder.Editor.Roads.Tests
{
/// <summary>Pipeline passo per passo: stati, riesecuzione parziale, controlli e copia della rete.</summary>
public sealed class CityPipelineTests
{
    private GameObject managerObject;
    private CityData cityData;
    private CityManager manager;

    [SetUp]
    public void SetUp()
    {
        managerObject = new GameObject("City Manager Pipeline Test");
        cityData = ScriptableObject.CreateInstance<CityData>();
        manager = managerObject.AddComponent<CityManager>();
        manager.SetCityData(cityData);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(managerObject);
        UnityEngine.Object.DestroyImmediate(cityData);
    }

    private sealed class FakeStep : ICityPipelineStep
    {
        public string Id { get; set; }
        public string DisplayName => Id;
        public int Order { get; set; }
        public bool Enabled = true;
        public Action<CityGenerationContext> Action;
        public int Runs;

        public bool CanExecute(CityGenerationContext context) => Enabled;

        public CityGenerationReport Execute(CityGenerationContext context)
        {
            Runs++;
            Action?.Invoke(context);
            return new CityGenerationReport { warnings = new List<string>() };
        }
    }

    private CityGenerationContext Context() => new CityGenerationContext { manager = manager, cityData = cityData };

    private List<ICityPipelineStep> Steps(out FakeStep roads, out FakeStep blocks, out FakeStep lots)
    {
        roads = new FakeStep { Id = "roads", Order = 1, Action = c => c.manager.AddNode(Vector3.zero) };
        blocks = new FakeStep { Id = "blocks", Order = 2 };
        lots = new FakeStep { Id = "lots", Order = 3 };
        return new List<ICityPipelineStep> { roads, blocks, lots };
    }

    [Test]
    public void Run_RecordsStatusTimesAndCounts()
    {
        var session = new CityPipelineSession();
        List<ICityPipelineStep> steps = Steps(out FakeStep roads, out _, out FakeStep lots);
        lots.Enabled = false;

        CityPipelineRunner.Run(Context(), steps, "test", session, 0, -1,
            new CityPipelineRunOptions { showProgress = false });

        Assert.That(session.records.Count, Is.EqualTo(3));
        Assert.That(session.records[0].status, Is.EqualTo(CityPipelineStepStatus.Done));
        Assert.That(session.records[0].nodes, Is.EqualTo(1));
        Assert.That(session.records[0].durationMs, Is.GreaterThanOrEqualTo(0));
        Assert.That(session.records[2].status, Is.EqualTo(CityPipelineStepStatus.Skipped));
        Assert.That(session.hasValidated, Is.True);
    }

    [Test]
    public void RunSingleStep_MarksFollowingStepsStale()
    {
        var session = new CityPipelineSession();
        List<ICityPipelineStep> steps = Steps(out FakeStep roads, out FakeStep blocks, out FakeStep lots);
        CityPipelineRunner.Run(Context(), steps, "test", session, 0, -1, new CityPipelineRunOptions { showProgress = false });

        CityPipelineRunner.Run(Context(), steps, "test", session, 1, 1, new CityPipelineRunOptions { showProgress = false });

        Assert.That(roads.Runs, Is.EqualTo(1), "I passi precedenti non vengono rieseguiti.");
        Assert.That(blocks.Runs, Is.EqualTo(2));
        Assert.That(lots.Runs, Is.EqualTo(1));
        Assert.That(session.records[0].status, Is.EqualTo(CityPipelineStepStatus.Done));
        Assert.That(session.records[1].status, Is.EqualTo(CityPipelineStepStatus.Done));
        Assert.That(session.records[2].status, Is.EqualTo(CityPipelineStepStatus.Stale));
    }

    [Test]
    public void FailingStep_StopsPipeline()
    {
        var session = new CityPipelineSession();
        List<ICityPipelineStep> steps = Steps(out _, out FakeStep blocks, out FakeStep lots);
        blocks.Action = c => throw new InvalidOperationException("boom");

        UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("boom"));
        CityGenerationReport report = CityPipelineRunner.Run(Context(), steps, "test", session, 0, -1,
            new CityPipelineRunOptions { showProgress = false });

        Assert.That(session.records[1].status, Is.EqualTo(CityPipelineStepStatus.Failed));
        Assert.That(session.records[1].error, Does.Contain("boom"));
        Assert.That(lots.Runs, Is.EqualTo(0));
        Assert.That(report.warnings, Has.Some.Contains("boom"));
    }

    [Test]
    public void Session_SyncKeepsResultsOfStepsWithSameId()
    {
        var session = new CityPipelineSession();
        List<ICityPipelineStep> steps = Steps(out _, out _, out _);
        CityPipelineRunner.Run(Context(), steps, "test", session, 0, -1, new CityPipelineRunOptions { showProgress = false });

        var reordered = new List<ICityPipelineStep> { steps[0], new FakeStep { Id = "zoning", Order = 2 }, steps[1], steps[2] };
        session.Sync(reordered, "test");

        Assert.That(session.records.Count, Is.EqualTo(4));
        Assert.That(session.records[1].status, Is.EqualTo(CityPipelineStepStatus.NotRun));
        Assert.That(session.records[2].id, Is.EqualTo("blocks"));
        Assert.That(session.records[2].status, Is.EqualTo(CityPipelineStepStatus.Done));
    }

    [Test]
    public void Validator_ReportsElementIds()
    {
        CityNode isolated = manager.AddNode(new Vector3(50f, 0f, 50f));
        CityBlock block = manager.AddBlock(new List<Vector3>
        {
            Vector3.zero, new Vector3(20f, 0f, 0f), new Vector3(20f, 0f, 20f), new Vector3(0f, 0f, 20f)
        });

        List<CityValidationIssue> issues = CityGenerationValidator.Collect(cityData);

        CityValidationIssue nodes = issues.Find(i => i.kind == CityElementKind.Node);
        CityValidationIssue blocks = issues.Find(i => i.kind == CityElementKind.Block);
        Assert.That(nodes, Is.Not.Null);
        Assert.That(nodes.ids, Is.EqualTo(new List<int> { isolated.id }));
        Assert.That(blocks, Is.Not.Null, "Un blocco senza zoning va segnalato.");
        Assert.That(blocks.ids, Is.EqualTo(new List<int> { block.id }));
    }

    [Test]
    public void CopyRoadNetwork_IsDeepAndKeepsIdsUnique()
    {
        CityData source = ScriptableObject.CreateInstance<CityData>();
        try
        {
            CityNode a = new CityNode(source.GetNextNodeID(), Vector3.zero);
            CityNode b = new CityNode(source.GetNextNodeID(), new Vector3(10f, 0f, 0f));
            source.nodes.Add(a);
            source.nodes.Add(b);
            CitySegment segment = new CitySegment(source.GetNextSegmentID(), a.id, b.id);
            source.segments.Add(segment);
            a.connectedSegmentIDs.Add(segment.id);
            b.connectedSegmentIDs.Add(segment.id);

            manager.AddNode(new Vector3(99f, 0f, 99f));
            cityData.CopyRoadNetworkFrom(source);

            Assert.That(cityData.nodes.Count, Is.EqualTo(2));
            Assert.That(cityData.segments.Count, Is.EqualTo(1));
            Assert.That(cityData.nodes[0], Is.Not.SameAs(a), "Copia profonda: l'anteprima può essere distrutta.");
            cityData.nodes[0].position = Vector3.one;
            Assert.That(a.position, Is.EqualTo(Vector3.zero));

            int nextId = cityData.GetNextNodeID();
            Assert.That(nextId, Is.GreaterThan(b.id), "I nuovi nodi non riusano gli ID copiati.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(source);
        }
    }
}
}
