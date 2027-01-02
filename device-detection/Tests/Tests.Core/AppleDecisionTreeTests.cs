/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2027 51 Degrees Mobile Experts Limited, Davidson House,
 * Forbury Square, Reading, Berkshire, United Kingdom RG1 3EU.
 *
 * This Original Work is licensed under the European Union Public Licence
 * (EUPL) v.1.2 and is subject to its terms as set out below.
 *
 * If a copy of the EUPL was not distributed with this file, You can obtain
 * one at https://opensource.org/licenses/EUPL-1.2.
 *
 * The 'Compatible Licences' set out in the Appendix to the EUPL (as may be
 * amended by the European Commission) shall be deemed incompatible for
 * the purposes of the Work and the provisions of the compatibility
 * clause in Article 5 of the EUPL shall not apply.
 *
 * If using the Work as, or as part of, a network application, by
 * including the attribution notice(s) required under Article 5 of the EUPL
 * in the end user terms of the application under an appropriate heading,
 * such notice(s) shall fulfill the requirements of that article.
 * ********************************************************************* */

using FiftyOne.DeviceDetection.Apple;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Text;

namespace FiftyOne.DeviceDetection.Tests.Core
{
    [TestClass]
    public class AppleDecisionTreeTests
    {
		public const string JSON_TEST_TREE = @"{
	""Version"": ""1.2"",
	""PublishDate"": ""2022-07-15T00:01:02.1234567Z"",
	""Data"": [{
			""m"": ""family"",
			""n"": [
				1,
				2
			]
		},
		{
			""m"": ""height"",
			""n"": [
				3
			],
			""v"": [
				""iPad""
			]
		},
		{
			""m"": ""width"",
			""n"": [
				4
			],
			""v"": [
				""iPhone""
			]
		},
		{
			""x"": 12345,
			""v"": [
				1024
			]
		},
		{
			""x"": 67890,
			""v"": [
				2048
			]
		}
	]}";

		/// <summary>
		/// Verify that the AppleDecisionTree.FromStream method loads the decision tree data
		/// correctly.
		/// </summary>
		[TestMethod]
        public void AppleDecisionTreeTest()
        {
			
			byte[] byteArray = Encoding.UTF8.GetBytes(JSON_TEST_TREE);
			using (var stream = new MemoryStream(byteArray))
			{
				var tree = AppleDecisionTree.FromStream(stream);

				// Verify tree metadata
				Assert.AreEqual(new Version(1, 2), tree.Version);
				Assert.AreEqual(2022, tree.PublishDate.Year);
				Assert.AreEqual(7, tree.PublishDate.Month);
				Assert.AreEqual(15, tree.PublishDate.Day);

				// Check root node values
				Assert.AreEqual("family", tree.Root.EvidenceKey);
				Assert.HasCount(2, tree.Root.Children);

				// Check first children
				Assert.IsNull(tree.Root.Children[0].ProfileId);
				Assert.AreEqual("height", tree.Root.Children[0].EvidenceKey);
				Assert.IsTrue(tree.Root.Children[0].Match("iPad"));
				Assert.IsFalse(tree.Root.Children[0].Match("iPhone"));
				Assert.IsNull(tree.Root.Children[1].ProfileId);
				Assert.AreEqual("width", tree.Root.Children[1].EvidenceKey);
				Assert.IsTrue(tree.Root.Children[1].Match("iPhone"));
				Assert.IsFalse(tree.Root.Children[1].Match("iPad"));

				// Check second children
				Assert.AreEqual(12345U, tree.Root.Children[0].Children[0].ProfileId);
				Assert.IsNull(tree.Root.Children[0].Children[0].EvidenceKey);
				Assert.IsTrue(tree.Root.Children[0].Children[0].Match(1024));
				Assert.IsTrue(tree.Root.Children[0].Children[0].Match("1024"));
				Assert.AreEqual(67890U, tree.Root.Children[1].Children[0].ProfileId);
				Assert.IsNull(tree.Root.Children[1].Children[0].EvidenceKey);
				Assert.IsTrue(tree.Root.Children[1].Children[0].Match(2048));
				Assert.IsTrue(tree.Root.Children[1].Children[0].Match("2048"));
			}
		}

		public const string JSON_RANGE_TREE = @"{
	// Comments and trailing commas are accepted.
	""Version"": ""2.3.4"",
	""PublishDate"": ""2023-01-02T03:04:05Z"",
	""Data"": [{
			""m"": ""screenratio"",
			""n"": [ 1, ""2"" ],
		},
		{
			""x"": ""111"",
			""r"": [ { ""a"": 1.5, ""b"": 2.5 } ]
		},
		{
			""x"": 222,
			""r"": [ { ""a"": ""0.5"", ""b"": 1 } ]
		}
	]}";

		/// <summary>
		/// Verify that range nodes are read from numbers and from strings,
		/// that child indexes and profile ids may be strings, and that
		/// comments and trailing commas are accepted.
		/// </summary>
		[TestMethod]
		public void AppleDecisionTreeRangeTest()
		{
			byte[] byteArray = Encoding.UTF8.GetBytes(JSON_RANGE_TREE);
			using (var stream = new MemoryStream(byteArray))
			{
				var tree = AppleDecisionTree.FromStream(stream);

				Assert.AreEqual(new Version(2, 3, 4), tree.Version);
				Assert.AreEqual(DateTimeKind.Utc, tree.PublishDate.Kind);
				Assert.AreEqual(
					new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc),
					tree.PublishDate);
				Assert.AreEqual("screenratio", tree.Root.EvidenceKey);
				Assert.HasCount(2, tree.Root.Children);

				var first = tree.Root.Children[0] as AppleDecisionTreeNodeRange;
				Assert.IsNotNull(first);
				Assert.AreEqual(111U, first.ProfileId);
				Assert.AreEqual(1.5f, first.EvidenceMin);
				Assert.AreEqual(2.5f, first.EvidenceMax);
				Assert.IsTrue(first.Match(2f));
				Assert.IsFalse(first.Match(3f));

				var second = tree.Root.Children[1] as AppleDecisionTreeNodeRange;
				Assert.IsNotNull(second);
				Assert.AreEqual(222U, second.ProfileId);
				Assert.AreEqual(0.5f, second.EvidenceMin);
				Assert.AreEqual(1f, second.EvidenceMax);
			}
		}

		/// <summary>
		/// A node whose list of children is null has none.
		/// </summary>
		[TestMethod]
		public void AppleDecisionTreeNullChildrenTest()
		{
			var json = JSON_TEST_TREE.Replace(
				"\"x\": 12345,", "\"x\": 12345, \"n\": null,");
			Assert.AreNotEqual(JSON_TEST_TREE, json);

			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
			var tree = AppleDecisionTree.FromStream(stream);

			var node = tree.Root.Children[0].Children[0];
			Assert.AreEqual(12345U, node.ProfileId);
			Assert.IsTrue(node.Children == null || node.Children.Count == 0);
		}

		/// <summary>
		/// Verify that a node other than the root with neither a 'v' nor an
		/// 'r' property is rejected.
		/// </summary>
		[TestMethod]
		public void AppleDecisionTreeNodeWithoutValueTest()
		{
			const string json = @"{
	""Version"": ""1.0"",
	""PublishDate"": ""2022-07-15T00:00:00Z"",
	""Data"": [ { ""n"": [ 1 ] }, { ""x"": 1 } ]
}";
			using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
			{
				var exception = Assert.ThrowsExactly<Exception>(
					() => AppleDecisionTree.FromStream(stream));
				StringAssert.Contains(exception.Message, "No 'v' or 'r'");
			}
		}

    }
}
