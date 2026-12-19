namespace GeoMap.Presentation.Tests
{
    using System;
    using System.Threading.Tasks;
    using GeoMap.Presentation.Services;
    using GeoMap.Presentation.ViewModels;
    using Xunit;

    public sealed class ViewModelTests : IDisposable
    {
        private readonly FakePlatform platform = new();

        public void Dispose()
        {
            platform.Dispose();
        }

        [Fact]
        public async Task New_project_is_created_opened_and_shown_on_the_map()
        {
            var projects = new ProjectService(platform, platform);
            var vm = new ProjectsViewModel(projects, new CalibrationService(projects), platform, platform, platform, platform);
            platform.Answers.Enqueue("Нива 12");

            await vm.NewCommand.ExecuteAsync(null);

            Assert.Equal("Нива 12", projects.Current?.Name);
            Assert.Equal(["//map"], platform.Routes);
        }

        [Fact]
        public async Task Deleting_a_project_asks_first()
        {
            var projects = new ProjectService(platform, platform);
            projects.Create("Пробен");
            var vm = new ProjectsViewModel(projects, new CalibrationService(projects), platform, platform, platform, platform);
            vm.RefreshCommand.Execute(null);
            var item = Assert.Single(vm.Projects);

            platform.Answers.Enqueue(false);
            await vm.DeleteCommand.ExecuteAsync(item);
            Assert.Single(projects.List());

            platform.Answers.Enqueue(true);
            await vm.DeleteCommand.ExecuteAsync(item);
            Assert.Empty(projects.List());
            Assert.Empty(vm.Projects);
        }

        [Theory]
        [InlineData(0.008, 0.015, "0.8 / 1.5 cm")]
        [InlineData(1.25, 2.4, "1.25 / 2.40 m")]
        public void Accuracy_is_shown_in_cm_under_a_metre(double horizontal, double vertical, string expected)
        {
            Assert.Equal(expected, MapViewModel.FormatAccuracy(horizontal, vertical));
        }
    }
}
