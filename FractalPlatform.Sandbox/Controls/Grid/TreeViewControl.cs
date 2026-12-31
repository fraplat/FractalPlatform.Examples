using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using FractalPlatform.Client.UI;
using FractalPlatform.Client.UI.DOM;
using FractalPlatform.Client.UI.DOM.Controls.Grid;

namespace FractalPlatform.Sandbox.Controls.Grid
{
    public class TreeViewControl : BaseControl
    {
        private const int BETWEEN = 2;

        private TreeView _tvTreeView = new TreeView();
        private Button _btnAdd = new Button();
        private Button _btnDel = new Button();

        public TreeViewControl(MainForm parentForm, TreeViewDOMControl domControl) : base(parentForm, domControl)
        {
            // 
            // pnlTreeViewControl
            // 
            Controls.Add(_tvTreeView);
            Controls.Add(_btnAdd);
            Controls.Add(_btnDel);
            Location = domControl.Location;
            Name = Helpers.EscapeName("pnlTreeViewControl_" + domControl.Key);
            Size = new Size(domControl.Parent.WidthInPx - 50, domControl.HeightInPx);
            TabIndex = 1;

            // 
            // tvTreeView
            // 
            _tvTreeView.Name = Helpers.EscapeName("tvTreeView" + domControl.Key);
            _tvTreeView.Size = new Size(Width, Height - UIConstants.Height);
            _tvTreeView.TabIndex = 2;
            _tvTreeView.HideSelection = false;
            _tvTreeView.NodeMouseDoubleClick += _tvTreeView_NodeMouseDoubleClick;

            // 
            // btnAdd
            // 
            _btnAdd.Name = Helpers.EscapeName("btnAdd_" + domControl.Key);
            _btnAdd.Size = new Size(40, UIConstants.Height);
            _btnAdd.Location = new Point(Width - 2 * _btnAdd.Width - BETWEEN, _tvTreeView.Height);
            _btnAdd.TabIndex = 3;
            _btnAdd.Text = "Add";
            _btnAdd.UseVisualStyleBackColor = true;
            _btnAdd.Visible = domControl.IsAllowCreate || domControl.IsAllowDelete;
            _btnAdd.Enabled = domControl.IsAllowCreate;
            _btnAdd.Click += _btnAdd_Click;

            // 
            // btnDel
            // 
            _btnDel.Name = Helpers.EscapeName("btnDel_" + domControl.Key);
            _btnDel.Size = new Size(40, UIConstants.Height);
            _btnDel.Location = new Point(Width - _btnDel.Width, _tvTreeView.Height);
            _btnDel.TabIndex = 4;
            _btnDel.Text = "Del";
            _btnDel.UseVisualStyleBackColor = true;
            _btnDel.Visible = domControl.IsAllowCreate || domControl.IsAllowDelete;
            _btnDel.Enabled = domControl.IsAllowDelete;
            _btnDel.Click += _btnDel_Click;

            if (domControl.DataTable.Rows.Count > 0)
            {
                AddNode(_tvTreeView.Nodes, domControl.Root);
            }

            _tvTreeView.ExpandAll();

            SetValidatonStyle();
        }

        private void AddNode(TreeNodeCollection nodes, DOMNode domNode)
        {
            var node = nodes.Add(domNode.Name, domNode.Text);

            node.Tag = domNode.Index; //index of the row

            foreach (var child in domNode)
            {
                AddNode(node.Nodes, child);
            }
        }

        private void _btnAdd_Click(object sender, EventArgs e)
        {
            var formFactory = ParentForm.DomForm.Context.FormFactory;

            ((TreeViewDOMControl)DOMControl).OnAddClick(formFactory, formFactory.ActiveHandleResult);

            ParentForm.RefreshForm();
        }

        private void _btnDel_Click(object sender, EventArgs e)
        {
            if (_tvTreeView.SelectedNode != null)
            {
                ((TreeViewDOMControl)DOMControl).OnDeleteClick(new List<int> { (int)_tvTreeView.SelectedNode.Tag },
                                                               ParentForm.DomForm.Context.FormFactory.ActiveHandleResult);

                ParentForm.DomForm.NeedRefreshForm = true;

                ParentForm.RefreshForm();
            }
        }

        private void _tvTreeView_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            //double click on the marker only folds the node
            if (e.Button == MouseButtons.Left && e.Node.Bounds.Contains(e.Location))
            {
                ((TreeViewDOMControl)DOMControl).OnDoubleClick(ParentForm.DomForm.Context.FormFactory,
                                                               (uint)(int)e.Node.Tag,
                                                               null,
                                                               ParentForm.DomForm.Context.CollIdentity);

                ParentForm.RefreshForm();
            }
        }

        protected override void CreateContextMenu()
        {
            _tvTreeView.NodeMouseClick += _tvTreeView_NodeMouseClick;
        }

        private void _tvTreeView_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            var contextMenus = ((TreeViewDOMControl)DOMControl).ContextMenus;

            var index = (int)e.Node.Tag;

            if (e.Button != MouseButtons.Right || contextMenus == null || index >= contextMenus.Count)
            {
                return;
            }

            _tvTreeView.SelectedNode = e.Node;

            // Dispose previous dynamic context menu
            _tvTreeView.ContextMenuStrip?.Dispose();

            var contextMenuStrip = new ContextMenuStrip();

            foreach (var contextMenuItem in contextMenus[index])
            {
                var menuItem = new ToolStripMenuItem(contextMenuItem.Text);

                menuItem.Tag = contextMenuItem.Action;

                menuItem.Click += ContextMenuItem_Click;

                contextMenuStrip.Items.Add(menuItem);
            }

            _tvTreeView.ContextMenuStrip = contextMenuStrip;

            contextMenuStrip.Show(_tvTreeView, e.Location);
        }

        protected override void ContextMenuItem_Click(object sender, EventArgs e)
        {
            if (_tvTreeView.SelectedNode != null)
            {
                var action = (string)((ToolStripMenuItem)sender).Tag;

                ((TreeViewDOMControl)DOMControl).OnMenuClick(action, (int)_tvTreeView.SelectedNode.Tag);

                ParentForm.RefreshForm();
            }
        }
    }
}