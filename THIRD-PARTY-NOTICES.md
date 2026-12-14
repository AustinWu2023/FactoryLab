# Third-party notices

FactoryLab 的原始碼中包含以下第三方資料。NuGet 與 npm 套件的授權以各套件本身為準，不列在這裡。

## OpenCC

- 來源：https://github.com/BYVoid/OpenCC （`data/dictionary/STCharacters.txt`、`data/dictionary/TWVariants.txt`）
- 授權：Apache License 2.0，全文見 [`src/Hosts/FactoryLab.Assistant/Resources/OpenCC-LICENSE.txt`](src/Hosts/FactoryLab.Assistant/Resources/OpenCC-LICENSE.txt)
- 使用方式：`scripts/generate-zh-tw-table.py` 從上述兩個檔案整理出「簡體專用字 → 台灣繁體」對照表 `src/Hosts/FactoryLab.Assistant/Resources/simplified-to-taiwan.txt`（有修改：只保留簡體專用字、套用台灣異體字，另外加入兩個簡繁共用、但在設備回答中只會是簡體用法的字，見腳本中的 `EXTRA`），由 Assistant 用來擋掉回答中的簡體字。
