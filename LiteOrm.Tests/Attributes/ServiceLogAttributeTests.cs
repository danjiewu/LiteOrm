#nullable enable
using LiteOrm;
using LiteOrm.Service;
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;


namespace LiteOrm.UnitTests
{
    /// <summary>
    /// Tests for LiteOrm.ServiceLogAttribute constructor behavior and assembly-level fallback.
    /// </summary>
    public class ServiceLogAttributeTests
    {
        /// <summary>
        /// Verifies that the parameterless constructor sets the LogLevel to Information
        /// and the LogFormat to Full by default.
        /// Input conditions: constructing ServiceLogAttribute with no parameters.
        /// Expected result: LogLevel equals ServiceLogLevel.Information and LogFormat equals LogFormat.Full.
        /// </summary>
        [Fact]
        public void ServiceLogAttribute_Ctor_DefaultsSet()
        {
            // Arrange
            // (no setup required)

            // Act
            var attr = new ServiceLogAttribute();

            // Assert
            Assert.Equal(ServiceLogLevel.Information, attr.LogLevel);
            Assert.Equal(LogFormat.Full, attr.LogFormat);
        }

        [Fact]
        public void ServiceLogAttribute_AttributeUsage_SupportsAssembly()
        {
            var usage = typeof(ServiceLogAttribute).GetCustomAttribute<AttributeUsageAttribute>();

            Assert.NotNull(usage);
            Assert.True(usage!.ValidOn.HasFlag(AttributeTargets.Assembly));
        }

        [Fact]
        public void LoadFrom_WithoutSemanticLog_UsesAssemblyDefault()
        {
            var type = CreateServiceType(
                assemblyLogLevel: ServiceLogLevel.Warning,
                assemblyLogFormat: LogFormat.Args,
                methodLogLevel: null,
                methodLogFormat: null);

            var desc = new ServiceDescription();
            desc.LoadFrom(type.GetMethod(nameof(IDynamicService.Run))!);

            Assert.Equal(ServiceLogLevel.Warning, desc.LogLevel);
            Assert.Equal(LogFormat.Args, desc.LogFormat);
        }

        [Fact]
        public void LoadFrom_WithMethodLog_OverridesAssemblyDefault()
        {
            var type = CreateServiceType(
                assemblyLogLevel: ServiceLogLevel.Warning,
                assemblyLogFormat: LogFormat.Args,
                methodLogLevel: ServiceLogLevel.Error,
                methodLogFormat: LogFormat.None);

            var desc = new ServiceDescription();
            desc.LoadFrom(type.GetMethod(nameof(IDynamicService.Run))!);

            Assert.Equal(ServiceLogLevel.Error, desc.LogLevel);
            Assert.Equal(LogFormat.None, desc.LogFormat);
        }

        [Fact]
        public void LoadFrom_WithTypeLog_OverridesAssemblyDefault()
        {
            var type = CreateServiceType(
                assemblyLogLevel: ServiceLogLevel.Warning,
                assemblyLogFormat: LogFormat.Args,
                methodLogLevel: null,
                methodLogFormat: null,
                typeLogLevel: ServiceLogLevel.Debug,
                typeLogFormat: LogFormat.ReturnValue);

            var desc = new ServiceDescription();
            desc.LoadFrom(type.GetMethod(nameof(IDynamicService.Run))!);

            Assert.Equal(ServiceLogLevel.Debug, desc.LogLevel);
            Assert.Equal(LogFormat.ReturnValue, desc.LogFormat);
        }

        [Fact]
        public void LoadFrom_WithoutAnyLog_UsesDefault()
        {
            var type = CreateServiceType(
                assemblyLogLevel: null,
                assemblyLogFormat: null,
                methodLogLevel: null,
                methodLogFormat: null);

            var desc = new ServiceDescription();
            desc.LoadFrom(type.GetMethod(nameof(IDynamicService.Run))!);

            Assert.Equal(ServiceLogLevel.Information, desc.LogLevel);
            Assert.Equal(LogFormat.Full, desc.LogFormat);
        }

        public interface IDynamicService
        {
            void Run();
        }

        private static Type CreateServiceType(
            ServiceLogLevel? assemblyLogLevel,
            LogFormat? assemblyLogFormat,
            ServiceLogLevel? methodLogLevel,
            LogFormat? methodLogFormat,
            ServiceLogLevel? typeLogLevel = null,
            LogFormat? typeLogFormat = null)
        {
            var assembly = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("LiteOrmServiceLog_" + Guid.NewGuid().ToString("N")),
                AssemblyBuilderAccess.Run);
            if (assemblyLogLevel.HasValue || assemblyLogFormat.HasValue)
            {
                assembly.SetCustomAttribute(CreateLogAttributeBuilder(assemblyLogLevel, assemblyLogFormat));
            }

            var module = assembly.DefineDynamicModule(assembly.GetName().Name!);
            var typeBuilder = module.DefineType("DynamicService", TypeAttributes.Public | TypeAttributes.Class);
            if (typeLogLevel.HasValue || typeLogFormat.HasValue)
            {
                typeBuilder.SetCustomAttribute(CreateLogAttributeBuilder(typeLogLevel, typeLogFormat));
            }

            var methodBuilder = typeBuilder.DefineMethod(
                nameof(IDynamicService.Run),
                MethodAttributes.Public,
                typeof(void),
                Type.EmptyTypes);
            methodBuilder.GetILGenerator().Emit(OpCodes.Ret);
            if (methodLogLevel.HasValue || methodLogFormat.HasValue)
            {
                methodBuilder.SetCustomAttribute(CreateLogAttributeBuilder(methodLogLevel, methodLogFormat));
            }

            var createdType = typeBuilder.CreateType()!;
            if (createdType.GetMethod(nameof(IDynamicService.Run)) is null)
            {
                throw new InvalidOperationException("Failed to create dynamic service method.");
            }
            return createdType;
        }

        private static CustomAttributeBuilder CreateLogAttributeBuilder(ServiceLogLevel? level, LogFormat? format)
        {
            var properties = Enumerable.Empty<PropertyInfo>().ToList();
            var values = new System.Collections.Generic.List<object?>();
            if (level.HasValue)
            {
                properties.Add(typeof(ServiceLogAttribute).GetProperty(nameof(ServiceLogAttribute.LogLevel))!);
                values.Add(level.Value);
            }
            if (format.HasValue)
            {
                properties.Add(typeof(ServiceLogAttribute).GetProperty(nameof(ServiceLogAttribute.LogFormat))!);
                values.Add(format.Value);
            }

            return new CustomAttributeBuilder(
                typeof(ServiceLogAttribute).GetConstructor(Type.EmptyTypes)!,
                Array.Empty<object>(),
                properties.ToArray(),
                values.ToArray());
        }
    }
}
