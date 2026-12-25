using System;
using System.Linq;
using System.Reflection;

using LiteOrm;
using LiteOrm.Common;
using Xunit;

namespace LiteOrm.Common.UnitTests
{
    public class DataSourceAttributeTests
    {
        /// <summary>
        /// Tests that the constructor with dataSourceName parameter correctly sets the DataSourceName property
        /// for various string inputs including null, empty, whitespace, special characters, and long strings.
        /// Expected result: The DataSourceName property should be set to the exact value passed to the constructor.
        /// </summary>
        /// <param name="dataSourceName">The data source name to pass to the constructor.</param>
        [Theory]
        [InlineData("TestConnection")]
        [InlineData("MyDatabaseConnection")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("\t")]
        [InlineData("   ")]
        [InlineData("Connection_With_Underscores")]
        [InlineData("Connection-With-Dashes")]
        [InlineData("Connection.With.Dots")]
        [InlineData("Connection!@#$%^&*()")]
        [InlineData("Connection\nWith\nNewlines")]
        [InlineData("Very.Long.Connection.Name.With.Multiple.Segments.And.Dots.That.Could.Represent.A.Complex.Database.Connection.String.Or.Identifier")]
        public void Constructor_WithDataSourceName_SetsDataSourceNameProperty(string? dataSourceName)
        {
            // Arrange & Act
            var attribute = new DataSourceAttribute(dataSourceName!);

            // Assert
            Assert.Equal(dataSourceName, attribute.DataSourceName);
        }

        /// <summary>
        /// Tests that the default constructor creates a valid instance with null DataSourceName.
        /// </summary>
        [Fact]
        public void DataSourceAttribute_DefaultConstructor_CreatesInstanceWithNullDataSourceName()
        {
            // Arrange & Act
            var attribute = new DataSourceAttribute();

            // Assert
            Assert.NotNull(attribute);
            Assert.Null(attribute.DataSourceName);
            Assert.Equal(SyncTableMode.Default, attribute.SyncTable);
            Assert.True(attribute.AutoGenerateColumns);
        }

        [Fact]
        public void DataSourceAttribute_AttributeUsage_SupportsAssemblyAndDisallowsMultiple()
        {
            var usage = typeof(DataSourceAttribute).GetCustomAttribute<AttributeUsageAttribute>();

            Assert.NotNull(usage);
            Assert.True(usage!.ValidOn.HasFlag(AttributeTargets.Assembly));
            Assert.False(usage.AllowMultiple);
        }

        [Fact]
        public void DataSourceAttribute_SyncTable_CanBeSet()
        {
            var attribute = new DataSourceAttribute { SyncTable = SyncTableMode.Always };

            Assert.Equal(SyncTableMode.Always, attribute.SyncTable);
        }

        [Fact]
        public void DataSourceAttribute_AutoGenerateColumns_CanBeSetToTrueOrFalse()
        {
            Assert.True(new DataSourceAttribute { AutoGenerateColumns = true }.AutoGenerateColumns);
            Assert.False(new DataSourceAttribute { AutoGenerateColumns = false }.AutoGenerateColumns);
        }

        [Fact]
        public void DataSourceAttribute_DoesNotDefineDataSourceConfigProperties()
        {
            var propertyNames = typeof(DataSourceAttribute).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name)
                .ToArray();

            Assert.DoesNotContain("ConnectionName", propertyNames);
            Assert.DoesNotContain("ConnectionString", propertyNames);
            Assert.DoesNotContain("ProviderType", propertyNames);
            Assert.DoesNotContain("SqlBuilderType", propertyNames);
            Assert.DoesNotContain("PoolSize", propertyNames);
            Assert.DoesNotContain("MaxPoolSize", propertyNames);
            Assert.DoesNotContain("ParamCountLimit", propertyNames);
            Assert.DoesNotContain("KeepAliveDuration", propertyNames);
            Assert.DoesNotContain("SlowQueryThreshold", propertyNames);
            Assert.DoesNotContain("ReadOnlyConfigs", propertyNames);
        }
    }
}
