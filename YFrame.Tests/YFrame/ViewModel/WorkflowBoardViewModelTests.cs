using System.IO;
using Xunit;
using YFrame.Service;
using YFrame.ViewModel;

namespace YFrame.Tests.YFrame.ViewModel
{
    /// <summary>
    /// WorkflowBoardViewModel 替换云端工作流和保留本地数据的测试。
    /// </summary>
    public class WorkflowBoardViewModelTests
    {
        private const string CloudWorkflowJson = """
            {
              "Flows": [
                {
                  "Id": "cloud-flow-1",
                  "Name": "云端流程",
                  "NextNodeId": 2,
                  "Nodes": [
                    {
                      "Id": "n1",
                      "Text": "云端步骤",
                      "Note": "",
                      "Done": true,
                      "Order": 1,
                      "X": 10,
                      "Y": 20
                    }
                  ],
                  "Edges": []
                }
              ],
              "ActiveId": "cloud-flow-1"
            }
            """;

        /// <summary>
        /// 合法云端文档应替换当前流程、选中云端 ActiveId 对应流程，并写回 workflows.json。
        /// </summary>
        [Fact]
        public void ReplaceWithJson_ValidDocument_ReplacesFlowsAndSavesLocalFile()
        {
            string? original = File.Exists(WorkflowStorage.FilePath)
                ? File.ReadAllText(WorkflowStorage.FilePath)
                : null;

            try
            {
                var viewModel = new WorkflowBoardViewModel();

                bool replaced = viewModel.ReplaceWithJson(CloudWorkflowJson);

                Assert.True(replaced);
                Assert.Single(viewModel.Flows);
                Assert.Equal("云端流程", viewModel.Flows[0].Name);
                Assert.Same(viewModel.Flows[0], viewModel.SelectedFlow);
                Assert.Equal("云端步骤", viewModel.SelectedFlow!.Nodes[0].Text);
                Assert.Equal("cloud-flow-1", viewModel.SelectedFlow.Id);
                Assert.Equal("云端流程", WorkflowStorage.Load().Flows[0].Name);
            }
            finally
            {
                RestoreWorkflowFile(original);
            }
        }

        /// <summary>
        /// 导出文本应包含当前流程，并且导出前会把当前工作流落盘到本地文件。
        /// </summary>
        [Fact]
        public void ExportJson_ReturnsCurrentWorkflowAndSavesLocalFile()
        {
            string? original = File.Exists(WorkflowStorage.FilePath)
                ? File.ReadAllText(WorkflowStorage.FilePath)
                : null;

            try
            {
                var viewModel = new WorkflowBoardViewModel();
                viewModel.ReplaceWithJson(CloudWorkflowJson);

                string json = viewModel.ExportJson();
                WorkflowDocument exported = WorkflowStorage.Deserialize(json);

                Assert.Single(exported.Flows);
                Assert.Equal("云端流程", exported.Flows[0].Name);
                Assert.Equal("cloud-flow-1", exported.ActiveId);
                Assert.True(File.Exists(WorkflowStorage.FilePath));
            }
            finally
            {
                RestoreWorkflowFile(original);
            }
        }

        /// <summary>
        /// 云端同步替换文档后新建的流程必须进入导出 JSON 和本地文件，
        /// 防止界面流程集合与底层文档集合脱节导致上传漏流程。
        /// </summary>
        [Fact]
        public void NewFlow_AfterReplaceWithJson_IsIncludedInExportAndLocalFile()
        {
            string? original = File.Exists(WorkflowStorage.FilePath)
                ? File.ReadAllText(WorkflowStorage.FilePath)
                : null;

            try
            {
                var viewModel = new WorkflowBoardViewModel();
                viewModel.ReplaceWithJson(CloudWorkflowJson);
                Assert.Single(viewModel.Flows);

                viewModel.NewFlow();
                Assert.Equal(2, viewModel.Flows.Count);

                string json = viewModel.ExportJson();
                WorkflowDocument exported = WorkflowStorage.Deserialize(json);

                Assert.Equal(2, exported.Flows.Count);
                Assert.Contains(exported.Flows, flow => flow.Name == "流程 2");
                Assert.Equal(2, WorkflowStorage.Load().Flows.Count);
            }
            finally
            {
                RestoreWorkflowFile(original);
            }
        }

        /// <summary>
        /// 损坏或空流程的云端文档不能覆盖本地工作流。
        /// </summary>
        [Fact]
        public void ReplaceWithJson_InvalidOrEmptyDocument_KeepsLocalFlows()
        {
            var viewModel = new WorkflowBoardViewModel();
            int originalFlowCount = viewModel.Flows.Count;

            Assert.False(viewModel.ReplaceWithJson("{invalid"));
            Assert.Equal(originalFlowCount, viewModel.Flows.Count);
            Assert.False(viewModel.ReplaceWithJson("{ \"Flows\": [] }"));
            Assert.Equal(originalFlowCount, viewModel.Flows.Count);
        }

        /// <summary>
        /// 恢复测试前的工作流文件；原文件不存在时清理测试产生的临时文件。
        /// </summary>
        /// <param name="original">测试前文件内容；null 表示原文件不存在。</param>
        private static void RestoreWorkflowFile(string? original)
        {
            if (original is null)
            {
                if (File.Exists(WorkflowStorage.FilePath))
                    File.Delete(WorkflowStorage.FilePath);
                return;
            }

            Directory.CreateDirectory(WorkflowStorage.DirectoryPath);
            File.WriteAllText(WorkflowStorage.FilePath, original);
        }
    }
}
