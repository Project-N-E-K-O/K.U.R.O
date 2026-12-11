# 物品 CSV 工具说明

当前工具的操作步骤和字段规则见 [CSV 数据导出与导入指南](CSV_EXPORT_IMPORT_GUIDE.md)。

- 命令行统一使用 scripts/tools/RunCsv.ps1；`-Mode Export -Scope All`导出全部九表，`-Mode Import -Scope All`回写全部九表。
- 只维护奖励时设置`-Scope Rewards`，Mode支持Export / Validate / Import，字段与事务边界见 [统一奖励规范](REWARD_SYSTEM.md)。
- 在 Godot 编辑器中运行 scripts/tools/RunCsvEditor.gd，在窗口选择操作与范围。只处理物品、技能、旧掉落、角色时选择“基础数据”。
- 本页旧版本中的 ItemDataCsv.gd 和 MODE 步骤属于早期工具方案。
