using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 修改前的摘要确认框：把 ApplyPreview 结构化展示给用户复核。
    /// 只读信息一律用 Label（AutoCAD 宿主下显示可靠），不引入复杂控件。
    /// 本窗体只负责渲染与返回 DialogResult，不执行任何业务或 CAD 操作。
    /// </summary>
    public class ApplyConfirmDialog : Form
    {
        // 布局常量（间距取自 UiTheme 统一刻度；组内紧凑、组间留白，形成清晰节奏）
        private const int DlgWidth = 470;
        private const int MarginX = UiTheme.SpaceL;
        private const int LabelH = UiTheme.LabelH;
        private const int RowStep = UiTheme.LabelH + UiTheme.SpaceXS;   // 同组行距 26
        private const int ContentTop = UiTheme.SpaceL;                  // 首行 y
        private const int GroupGap = UiTheme.SpaceM;                    // 组间留白 12

        public ApplyConfirmDialog(ApplyPreview preview)
        {
            Text = (preview.BatchCellCount == 0 && preview.PendingCellCount > 0) ? "确认重试" : "确认修改";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            Font = UiTheme.FontBody;
            BackColor = UiTheme.BgBase;

            IList<string> lines = preview.ChangeLines ?? new List<string>();
            IList<string> pendingLines = preview.PendingLines ?? new List<string>();
            int y = ContentTop;

            // 头部说明：只有失败草稿时是“重试”，不是首次提交。
            bool retryOnly = preview.BatchCellCount == 0 && preview.PendingCellCount > 0;
            AddLabel(retryOnly ? "即将重试以下失败草稿，请核对：" : "即将提交以下修改，请核对：",
                MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain, true);
            y += RowStep + GroupGap;

            // 块类型 / 对象数 / 修改属性：三项关键范围信息
            AddLabel("块类型：" + (preview.BlockTypeName ?? ""), MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
            y += RowStep;
            AddLabel("本次对象：" + preview.TotalBlocks + " 个块 / " + preview.TotalCells + " 个修改格",
                MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
            y += RowStep;
            string composition = "";
            if (preview.PendingCellCount > 0) composition += "失败待重试 " + preview.PendingCellCount + " 格";
            if (preview.BatchCellCount > 0)
            {
                if (composition.Length > 0) composition += "，";
                composition += "批量目标 " + preview.BatchCellCount + " 格";
            }
            AddLabel("范围构成：" + (composition.Length == 0 ? "（无）" : composition),
                MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
            y += RowStep;
            AddLabel("修改属性：" + (string.IsNullOrEmpty(preview.AttributeTag) ? "多个属性（失败待重试）" : preview.AttributeTag),
                MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
            y += RowStep;

            if (preview.LockedBlockLayerNames != null && preview.LockedBlockLayerNames.Count > 0)
            {
                AddLabel("锁定图层：" + string.Join("、", preview.LockedBlockLayerNames)
                         + " 已锁定；属性文字在未锁层，确认后会修改这些块的属性。",
                    MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.ErrorText);
                y += RowStep;
            }

            if (preview.MissingAttributeCount > 0 || preview.ConstantAttributeCount > 0)
            {
                string skip = "";
                if (preview.MissingAttributeCount > 0)
                    skip += preview.MissingAttributeCount + " 个修改格无此属性";
                if (preview.ConstantAttributeCount > 0)
                {
                    if (skip.Length > 0) skip += "，";
                    skip += preview.ConstantAttributeCount + " 个修改格的属性为常量";
                }
                AddLabel("其中 " + skip + "，将跳过不写。", MarginX, y, DlgWidth - 2 * MarginX, LabelH,
                    UiTheme.ErrorText);
                y += RowStep;
            }

            // 失败草稿明细：按属性标签汇总，最多展示 6 行，避免固定框过高
            if (pendingLines.Count > 0)
            {
                y += GroupGap;
                AddLabel("失败待重试（蓝字，尚未写入图纸）：", MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextSub);
                y += RowStep;
                int shown = Math.Min(pendingLines.Count, 6);
                for (int i = 0; i < shown; i++)
                {
                    AddLabel("    " + pendingLines[i], MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
                    y += RowStep;
                }
                if (pendingLines.Count > shown)
                {
                    AddLabel("    …另有 " + (pendingLines.Count - shown) + " 个属性未展开", MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextSub);
                    y += RowStep;
                }
            }

            // 批量内容明细：全部目标都与失败草稿冲突时 batch=0，不能显示“批量内容（0 格）”。
            if (lines.Count > 0 && preview.BatchCellCount > 0)
            {
                y += GroupGap;
                AddLabel("批量内容（" + preview.BatchCellCount + " 格）：", MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextSub);
                y += RowStep;
                foreach (string line in lines)
                {
                    AddLabel("    " + line, MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.TextMain);
                    y += RowStep;
                }
            }

            if (preview.ConflictCellCount > 0)
            {
                y += GroupGap;
                AddLabel("注意：" + preview.ConflictCellCount + " 格已有失败草稿，批量值不会覆盖这些格。",
                    MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.ErrorText);
                y += RowStep;
            }
            if (preview.ClearCellCount > 0)
            {
                AddLabel("注意：本次将清空 " + preview.ClearCellCount + " 格（写入空值）。",
                    MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.ErrorText);
                y += RowStep;
            }

            // 作用域警示：跨组勾选时明确本次范围
            if (preview.OtherGroupsSelected > 0)
            {
                y += GroupGap;
                AddLabel("注意：其它分组还有 " + preview.OtherGroupsSelected + " 行处于勾选状态，本次不会修改。",
                    MarginX, y, DlgWidth - 2 * MarginX, LabelH, UiTheme.ErrorText);
                y += RowStep;
            }

            // UNDO 粒度提示：本次（失败重试 + 批量）一个事务；此前已单独写入的单格需分别撤销
            y += GroupGap;
            AddLabel("本次修改（含失败草稿重试）在一个事务内提交，按一次 Ctrl+Z 可撤销本次；"
                     + "此前已单独写入的单格修改需分别撤销。",
                MarginX, y, DlgWidth - 2 * MarginX, LabelH * 2, UiTheme.TextSub);
            y += LabelH * 2;

            // 先按实际内容算高，再统一加按钮，避免固定框底部被裁
            int clientH = y + UiTheme.SpaceL + UiTheme.BtnH + UiTheme.BtnBottomMargin;
            ClientSize = new Size(DlgWidth, clientH);
            UiTheme.AddDialogButtons(this, retryOnly ? "确认重试" : "确认修改", "取消", true);
        }

        private void AddLabel(string text, int x, int y, int w, int h, Color color, bool bold = false)
        {
            // 只读说明统一用 Label；粗体仅用于头部一行
            Controls.Add(new Label
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                ForeColor = color, Font = bold ? UiTheme.FontHead : UiTheme.FontBody,
                BackColor = UiTheme.BgBase
            });
        }
    }
}
