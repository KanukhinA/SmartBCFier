using System;
using System.Collections.ObjectModel;
using Bcfier.Bcf;
using Bcfier.Bcf.Bcf2;
using Bcfier.Data;
using Bcfier.Data.Utils;
using Xunit;

namespace Bcfier.Tests
{
    public class BcfViewpointComponentIdHintTests
    {
        [Fact]
        public void ApplyAuthoringToolIds_FromComment_AnyCategory()
        {
            Guid exportGuid = Guid.Parse("9db04988-7e4f-4cf5-9103-02548da486b0");
            string ifcGuid = IfcGuid.ToIfcGuid(exportGuid);
            var component = new Component { IfcGuid = ifcGuid };
            var issue = CreateIssueWithComponent(
                component,
                "[Pfosten rechteckig:SP_Schueco_FWS-50_Mull:3094860](9db04988-7e4f-4cf5-9103-02548da486b0) (Member)");

            BcfViewpointComponents.ApplyAuthoringToolIdsFromIssueText(issue);

            Assert.Equal("3094860", component.AuthoringToolId);
        }

        [Fact]
        public void ApplyAuthoringToolIds_FromDescription_DoesNotOverwriteExistingId()
        {
            var component = new Component
            {
                IfcGuid = "abc",
                AuthoringToolId = "111"
            };
            var issue = new Markup
            {
                Topic = new Topic
                {
                    Description = "[Wall:Type:222](9db04988-7e4f-4cf5-9103-02548da486b0)"
                },
                Viewpoints = new ObservableCollection<ViewPoint>
                {
                    new ViewPoint { VisInfo = new VisualizationInfo() }
                }
            };

            BcfViewpointComponents.ApplyAuthoringToolIdsFromIssueText(issue);

            Assert.Equal("111", component.AuthoringToolId);
        }

        [Fact]
        public void ApplyAuthoringToolIds_WithoutGuidMatch_AssignsIdsInCommentOrder()
        {
            var wall = new Component { IfcGuid = "aaaaaaaaaaaaaaaaaaaaaa" };
            var door = new Component { IfcGuid = "bbbbbbbbbbbbbbbbbbbbbb" };
            var issue = new Markup
            {
                Topic = new Topic
                {
                    Description = "[Wall:Type:111](11111111-1111-1111-1111-111111111111) [Door:Type:222](22222222-2222-2222-2222-222222222222)"
                },
                Viewpoints = new System.Collections.ObjectModel.ObservableCollection<ViewPoint>
                {
                    new ViewPoint
                    {
                        VisInfo = new VisualizationInfo
                        {
                            Components = new Components
                            {
                                Visibility = new ComponentVisibility
                                {
                                    Exceptions = new[] { wall, door }
                                }
                            }
                        }
                    }
                }
            };

            BcfViewpointComponents.ApplyAuthoringToolIdsFromIssueText(issue);

            Assert.Equal("111", wall.AuthoringToolId);
            Assert.Equal("222", door.AuthoringToolId);
        }

        [Fact]
        public void ApplyAuthoringToolIds_WithoutMarkdownGuid_StillParsesNumericId()
        {
            var component = new Component { IfcGuid = "cccccccccccccccccccccc" };
            var issue = CreateIssueWithComponent(component, "[Basic Wall:Generic:555] (Member)");

            BcfViewpointComponents.ApplyAuthoringToolIdsFromIssueText(issue);

            Assert.Equal("555", component.AuthoringToolId);
        }

        [Fact]
        public void ApplyAuthoringToolIds_UsesIdsFromCommentLinkedToViewpoint()
        {
            var firstA = new Component { IfcGuid = "aaaaaaaaaaaaaaaaaaaaaa" };
            var firstB = new Component { IfcGuid = "bbbbbbbbbbbbbbbbbbbbbb" };
            var secondA = new Component { IfcGuid = "cccccccccccccccccccccc" };
            var secondB = new Component { IfcGuid = "dddddddddddddddddddddd" };

            var vp1 = Guid.NewGuid().ToString();
            var vp2 = Guid.NewGuid().ToString();
            var issue = new Markup
            {
                Topic = new Topic { Description = "clash" },
                Comment = new ObservableCollection<Comment>
                {
                    new Comment
                    {
                        Comment1 = "[A:T:111](11111111-1111-1111-1111-111111111111) [B:T:222](22222222-2222-2222-2222-222222222222)",
                        Viewpoint = new CommentViewpoint { Guid = vp1 }
                    },
                    new Comment
                    {
                        Comment1 = "[C:T:333](33333333-3333-3333-3333-333333333333) [D:T:444](44444444-4444-4444-4444-444444444444)",
                        Viewpoint = new CommentViewpoint { Guid = vp2 }
                    }
                },
                Viewpoints = new ObservableCollection<ViewPoint>
                {
                    new ViewPoint
                    {
                        Guid = vp1,
                        VisInfo = new VisualizationInfo
                        {
                            Components = new Components
                            {
                                Visibility = new ComponentVisibility
                                {
                                    Exceptions = new[] { firstA, firstB }
                                }
                            }
                        }
                    },
                    new ViewPoint
                    {
                        Guid = vp2,
                        VisInfo = new VisualizationInfo
                        {
                            Components = new Components
                            {
                                Visibility = new ComponentVisibility
                                {
                                    Exceptions = new[] { secondA, secondB }
                                }
                            }
                        }
                    }
                }
            };

            BcfViewpointComponents.ApplyAuthoringToolIdsFromIssueText(issue);

            Assert.Equal("111", firstA.AuthoringToolId);
            Assert.Equal("222", firstB.AuthoringToolId);
            Assert.Equal("333", secondA.AuthoringToolId);
            Assert.Equal("444", secondB.AuthoringToolId);
            Assert.Equal(111, firstA.LinkedElementId);

            BcfHostCapabilities.ConfigureRevit();
            try
            {
                Assert.True(firstA.CanSelectInModel);
            }
            finally
            {
                BcfHostCapabilities.ConfigureStandaloneWin();
            }

            Assert.False(firstA.CanSelectInModel);
        }

        [Fact]
        public void ParseElementIdTextHints_ReturnsClickableRanges()
        {
            const string text =
                "Элементы [Pfosten:Mull:3094429](7675260c-d27f-4025-9ba6-c6d9dc21d827) и [Door:Type:9326711](b3c7f528-8a8b-4661-8d04-28df055fc6bb)";

            var hints = BcfViewpointComponents.ParseElementIdTextHints(text);

            Assert.Equal(2, hints.Count);
            Assert.Equal(3094429, hints[0].ElementId);
            Assert.Equal(9326711, hints[1].ElementId);
            Assert.Contains("3094429", hints[0].Text);
        }

        [Fact]
        public void VisibilityExceptions_ExposesExceptionsSeparatelyFromSelection()
        {
            var selection = new Component { IfcGuid = "selGuid_______________" };
            var exception = new Component { IfcGuid = "excGuid_______________" };
            var components = new Components
            {
                Selection = new[] { selection },
                Visibility = new ComponentVisibility
                {
                    Exceptions = new[] { exception }
                }
            };

            Assert.True(components.HasViewElements);
            Assert.Single(components.Selection);
            Assert.Single(components.VisibilityExceptions);
            Assert.Equal("excGuid_______________", components.VisibilityExceptions[0].IfcGuid);
            Assert.Equal(2, components.DisplayComponents.Length);
        }

        private static Markup CreateIssueWithComponent(Component component, string commentText)
        {
            return new Markup
            {
                Topic = new Topic { Description = "clash" },
                Comment = new ObservableCollection<Comment>
                {
                    new Comment { Comment1 = commentText }
                },
                Viewpoints = new ObservableCollection<ViewPoint>
                {
                    new ViewPoint
                    {
                        VisInfo = new VisualizationInfo
                        {
                            Components = new Components
                            {
                                Visibility = new ComponentVisibility
                                {
                                    Exceptions = new[] { component }
                                }
                            }
                        }
                    }
                }
            };
        }
    }
}
