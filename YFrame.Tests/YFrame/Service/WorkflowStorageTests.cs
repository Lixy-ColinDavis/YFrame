using System.Collections.ObjectModel;
using Xunit;
using YFrame.Model;
using YFrame.Service;

namespace YFrame.Tests.YFrame.Service
{
    /// <summary>
    /// WorkflowStorage 的工作流 JSON 序列化与反序列化测试。
    /// </summary>
    public class WorkflowStorageTests
    {
        /// <summary>
        /// 完整工作流文档经过序列化和反序列化后，流程、节点、连线和 ActiveId 应保持一致。
        /// </summary>
        [Fact]
        public void SerializeAndDeserialize_RoundTrip_PreservesDocument()
        {
            var flow = new WorkflowDefinition
            {
                Id = "cloud-flow",
                Name = "云端流程",
                NextNodeId = 2
            };
            flow.Nodes.Add(new WorkflowNode
            {
                Id = "n1",
                Text = "云端步骤",
                Note = "备注",
                Done = true,
                Order = 1,
                X = 12,
                Y = 34
            });
            flow.Edges.Add(new WorkflowEdge
            {
                From = "n1",
                To = "n1",
                FromDir = "right",
                ToDir = "left"
            });

            var document = new WorkflowDocument
            {
                ActiveId = "cloud-flow",
                Flows = new ObservableCollection<WorkflowDefinition> { flow }
            };

            string json = WorkflowStorage.Serialize(document);
            WorkflowDocument restored = WorkflowStorage.Deserialize(json);

            Assert.Equal("cloud-flow", restored.ActiveId);
            Assert.Single(restored.Flows);
            WorkflowDefinition restoredFlow = restored.Flows[0];
            Assert.Equal("云端流程", restoredFlow.Name);
            Assert.Single(restoredFlow.Nodes);
            Assert.Equal("云端步骤", restoredFlow.Nodes[0].Text);
            Assert.True(restoredFlow.Nodes[0].Done);
            Assert.Single(restoredFlow.Edges);
        }

        /// <summary>
        /// 空 JSON 或结构不合法时应抛出异常，由调用方决定保留本地数据。
        /// </summary>
        [Fact]
        public void Deserialize_InvalidJson_Throws()
        {
            Assert.Throws<ArgumentException>(() => WorkflowStorage.Deserialize(""));
            Assert.ThrowsAny<System.Text.Json.JsonException>(
                () => WorkflowStorage.Deserialize("{invalid"));
        }
    }
}
