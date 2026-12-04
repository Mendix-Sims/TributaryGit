using System;
using System.Collections.Generic;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TributaryGit.ViewModels
{
    public class ChangeTreeNode : ObservableObject
    {
        public string FullPath { get; set; }
        public string DisplayName { get; set; }
        public int Depth { get; private set; } = 0;
        public Models.Change Change { get; set; } = null;
        public string MendixLabel => Change?.MendixLabel ?? string.Empty;

        // Model units are already shown by module and document name in the tree, so their label pill is redundant there.
        public bool HasMendixLabel => (Change?.HasMendixLabel ?? false) && string.IsNullOrEmpty(Change.MendixDocument);

        /// <summary>A grouping folder that does not exist on disk ("Model › MyFirstModule"). Folder-path actions skip it.</summary>
        public bool IsVirtual => FullPath != null && FullPath.StartsWith(VirtualPrefix, StringComparison.Ordinal);

        public const string VirtualPrefix = "\u200B";
        public List<ChangeTreeNode> Children { get; set; } = new List<ChangeTreeNode>();

        public bool IsFolder
        {
            get => Change == null;
        }

        public bool ShowConflictMarker
        {
            get => Change is { IsConflicted: true };
        }

        public string ConflictMarker
        {
            get => Change?.ConflictMarker ?? string.Empty;
        }

        /// <summary>Conflicted files in this folder and its subfolders (shown on the folder row, also when it is collapsed).</summary>
        public int ConflictCount { get; private set; }
        public bool ShowFolderConflicts => IsFolder && ConflictCount > 0;
        public string FolderConflictText => ConflictCount == 1 ? "1 conflict" : $"{ConflictCount} conflicts";

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value);
        }

        public ChangeTreeNode(Models.Change c)
        {
            FullPath = c.Path;
            DisplayName = string.IsNullOrEmpty(c.MendixDocument) ? Path.GetFileName(c.Path) : c.MendixDocument;
            Change = c;
            IsExpanded = false;
        }

        public ChangeTreeNode(string path, bool isExpanded)
        {
            FullPath = path;
            DisplayName = Path.GetFileName(path).TrimStart(VirtualPrefix[0]); // the marker is internal only
            IsExpanded = isExpanded;
        }

        public static List<ChangeTreeNode> Build(IList<Models.Change> changes, HashSet<string> folded, bool compactFolders)
        {
            var nodes = new List<ChangeTreeNode>();
            var folders = new Dictionary<string, ChangeTreeNode>();

            foreach (var c in changes)
            {
                // Mendix model units: "Model/<module>/<document>" instead of "mprcontents/xx/yy/<guid>.mxunit".
                var treePath = string.IsNullOrEmpty(c.MendixDocument)
                    ? c.Path
                    : $"{VirtualPrefix}Model/{c.MendixModule.Replace('/', '∕')}/{c.MendixDocument}";

                var sepIdx = treePath.IndexOf('/');
                if (sepIdx == -1)
                {
                    nodes.Add(new ChangeTreeNode(c));
                }
                else
                {
                    ChangeTreeNode lastFolder = null;

                    while (sepIdx != -1)
                    {
                        var folder = treePath.Substring(0, sepIdx);
                        if (folders.TryGetValue(folder, out var value))
                        {
                            lastFolder = value;
                        }
                        else if (lastFolder == null)
                        {
                            lastFolder = new ChangeTreeNode(folder, !folded.Contains(folder));
                            folders.Add(folder, lastFolder);
                            InsertFolder(nodes, lastFolder);
                        }
                        else
                        {
                            var cur = new ChangeTreeNode(folder, !folded.Contains(folder));
                            folders.Add(folder, cur);
                            InsertFolder(lastFolder.Children, cur);
                            lastFolder = cur;
                        }

                        sepIdx = treePath.IndexOf('/', sepIdx + 1);
                    }

                    lastFolder?.Children.Add(new ChangeTreeNode(c));
                }
            }

            if (compactFolders)
            {
                foreach (var node in nodes)
                    Compact(node);
            }

            SortAndSetDepth(nodes, 0);

            folders.Clear();
            return nodes;
        }

        private static void InsertFolder(List<ChangeTreeNode> collection, ChangeTreeNode subFolder)
        {
            for (int i = 0; i < collection.Count; i++)
            {
                if (!collection[i].IsFolder)
                {
                    collection.Insert(i, subFolder);
                    return;
                }
            }

            collection.Add(subFolder);
        }

        private static void Compact(ChangeTreeNode node)
        {
            var childrenCount = node.Children.Count;
            if (childrenCount == 0)
                return;

            if (childrenCount > 1)
            {
                foreach (var c in node.Children)
                    Compact(c);
                return;
            }

            var child = node.Children[0];
            if (child.Change != null)
                return;

            node.FullPath = $"{node.FullPath}/{child.DisplayName}";
            node.DisplayName = $"{node.DisplayName} / {child.DisplayName}";
            node.IsExpanded = child.IsExpanded;
            node.Children = child.Children;
            Compact(node);
        }

        private static void SortAndSetDepth(List<ChangeTreeNode> nodes, int depth)
        {
            foreach (var node in nodes)
            {
                node.Depth = depth;
                if (node.IsFolder)
                {
                    SortAndSetDepth(node.Children, depth + 1);
                    node.ConflictCount = 0;
                    foreach (var child in node.Children)
                        node.ConflictCount += child.IsFolder ? child.ConflictCount : child.ShowConflictMarker ? 1 : 0;
                }
            }

            nodes.Sort((l, r) =>
            {
                if (l.IsFolder == r.IsFolder)
                    return Models.NumericSort.Compare(l.DisplayName, r.DisplayName);
                return l.IsFolder ? -1 : 1;
            });
        }

        private bool _isExpanded = true;
    }
}
