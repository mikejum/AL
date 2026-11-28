using System.Reflection;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class LabourDefaultsTests
{
    [Fact]
    public void LabourDefaultsArePerOperationAndRejectInvalidValues()
        => UiThread.Run(() =>
        {
            var consumeKey = OperationDefaults.LabourKey(Consumption.DefaultsKey);
            var addKey = OperationDefaults.LabourKey(1);
            var settings = UserSettings.Current.OperationDefaults;
            var saved = new[] { consumeKey, addKey }.ToDictionary(key => key, key => settings.GetValueOrDefault(key));
            try
            {
                settings.Remove(consumeKey);
                settings.Remove(addKey);

                var dialog = new MainHost.DialogStub();
                var repo = DispatchProxy.Create<IReferenceRepository, EmptyFieldsRepository>();
                var page = new DefaultsViewModel(repo, dialog);
                Assert.True(page.Load());
                var consume = Assert.Single(page.UserRows, row => row.Key == consumeKey);
                var add = Assert.Single(page.UserRows, row => row.Key == addKey);
                Assert.Equal(LabourField.FieldName, consume.PropertyName);
                Assert.Empty(consume.Value);
                Assert.Empty(add.Value);

                add.Value = "1,25";
                consume.ValueField.Value = "текст";
                FieldFocus.Target? target = null;
                void CaptureTarget(FieldFocus.Target request) => target = request;
                FieldFocus.Requested += CaptureTarget;
                try
                {
                    page.SaveCommand.Execute(null);
                }
                finally
                {
                    FieldFocus.Requested -= CaptureTarget;
                    FieldFocus.Done();
                }
                Assert.Single(dialog.Messages);
                Assert.Same(consume, page.Current);
                Assert.Same(consume.ValueField, target?.Field);
                Assert.True(consume.ValueField.Invalid);
                Assert.True(page.HasChanges);
                Assert.False(settings.ContainsKey(addKey));
                Assert.False(settings.ContainsKey(consumeKey));

                settings[addKey] = "1,25";
                settings[consumeKey] = "";
                var labour = new LabourField(alwaysVisible: true);
                labour.AddTo(new List<FieldEntry>(), 1);
                Assert.Equal("1,25", labour.Field.Value);
                labour.AddTo(new List<FieldEntry>(), Consumption.DefaultsKey);
                Assert.Empty(labour.Field.Value);
            }
            finally
            {
                foreach (var (key, value) in saved)
                {
                    if (value is null)
                        settings.Remove(key);
                    else
                        settings[key] = value;
                }
            }
        });

    public class EmptyFieldsRepository : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name is nameof(IReferenceRepository.GetOperationFields) or nameof(IReferenceRepository.GetPhaseFields)
                ? Array.Empty<PhaseFieldInfo>()
                : throw new NotSupportedException(targetMethod?.Name);
    }
}
