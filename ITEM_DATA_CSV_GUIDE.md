# 物品 CSV 工具说明

当前工具的操作步骤和字段规则见 [CSV 数据导出与导入指南](CSV_EXPORT_IMPORT_GUIDE.md)。

- 导出使用 scripts/tools/run_export.ps1，生成物品、技能、旧掉落、角色、酒店房间及奖励四表，合计九张。
- 只维护奖励时使用 scripts/tools/RunRewardCsv.ps1 的 Export / Validate / Import，字段与事务边界见 [统一奖励规范](REWARD_SYSTEM.md)。
- 在 Godot 编辑器中运行 scripts/tools/RunImportCsv.gd，将 CSV 改动写回资源或角色场景。
- 本页旧版本中的 ItemDataCsv.gd 和 MODE 步骤属于早期工具方案。
