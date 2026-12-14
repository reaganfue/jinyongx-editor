# 版本、樣本與資料依據

[回到功能決策](README.md) · [功能規格](FeatureSpec.md) · [驗收計畫](DevelopmentPlan.md)

## 0.8.0　SSWS V19 戰場判定

- 本機 `battles.xml` 有 825 場戰鬥定義。組件的 `BattleField.Sprites` 列出當局單位，`BattleSprite.Team` 取自 `BattleRole.Team`。此版按 1 判我方、2 判敵方，其他值略過。角色名字、存檔隊員排序、是否手控及當下誰行動均不決定陣營。角色倒下以 `IsDead` 和生命值判斷。
- `BattleField.Init` 重設場次。`Update` 僅在等待行動、下一人行動及 AI 至 Acting 狀態取樣。劇情、勝敗和未知狀態不生效。狀態取自 `Status` 與增益清單，行動條取自 `Sp`。武學清單沿用 `GetAvaliableSkills`，`SkillCdRecover` 清除技能的 `CurrentCd`，保留道具冷卻。
- 生命、內力、怒氣會同步至角色。鎖定保留遊戲原有 setter，維持生命及內力當前上限、怒氣 100。負面狀態依 `IsDebuff` 分類，額外模組狀態須逐項確認。傷害調整只介入 `AttackLogic.Attack` 主攻的正值傷害分支，倍率結果捨去小數並限制在 Int32 內，保留遊戲後續復活判定。
- 組件驗證以原版 SHA-256 前綴 `9CEF7A80` 和 900 版前綴 `573AC211` 為對照。實作核對完整雜湊或從已知原版逐位元組重建。只把內嵌模組的靜態類別移入遊戲，建置用型別及測試驅動器不移入。此版與遊戲內附 mscorlib 2.0 的 61 個成員引用簽章相符。
- 上述為本機靜態檢查與模擬依據。Unity 執行期的目錄解析、失焦、動畫及勝負結算仍須以隔離進度測試。

## 0.7.0　社群物品編輯器與 SSWS V19 的差異

對照 [Mikessking/jyx-mod-item-editor 的 item_editor.py](https://github.com/Mikessking/jyx-mod-item-editor/blob/main/item_editor.py)（本次檢視的檔案物件 `72fc415ffeb3dc1564008695f7daaf7674041694`）與本機明文資料。沿用本專案 C#、WPF 及備份收據，授權見 [ThirdPartyNotices.txt](src/ThirdPartyNotices.txt)。社群工具處理物品與圖示。選槽、入袋、三類武學與秘籍為本專案功能。

- 原始三槽樣本有 567 件物品，另以含一件自創物品的 568 件單槽副本核對。商店使用 `sale/@name`，角色使用 `items/item/@name`，劇情有 `ITEM` 動作及 `have_item` 條件。另核對道具數量條件與各槽持有。加密表、Lua、引擎內部與外部模組無法證明無引用。
- 移植九種範本、數量條件、效果等級、附帶武學及進階欄位。社群範本的 `att_atk`、`att_def` 和 V19 既有的 `attack`、`defence` 不同。V19 樣本未見類別 13、14，類別 11 有丹藥用途。保留原文並提示，禮包、暗器、武學秘籍不預填未核實的劇情、動畫及招式參數。
- 整批暫存需明確選取，術語與快捷鍵見[操作手冊](QuickStart.md)。圖示以 Windows 解碼轉 PNG，WebP 取決於系統解碼器。圖示與定義分開確認。原安裝寫入需可辨識的 SSWS V19 槽位，未擴大到其他 MOD 或平台。

## 0.6.4　人物好感的依據

在 SSWS V19 的 `storys.xml`、`globaltrigger.xml` 解析有效 XML 節點，僅取 `HAOGAN` 動作與 `haogan_less_than`、`haogan_more_than` 條件中能分離對象和整數的值。排除劇情計數與門派，對上 87 個唯一角色鍵。另有兩筆動作用 `杨念昔#10`，唯一顯示名對上 `roles.xml` 的 `黄衫女子`，故只用 `HAOGAN杨念昔`。

兩份不同階段的 V19 進度另有 12 個相同人物鍵，原值均為 50。郭襄、阿朱、周芷若、趙敏、阿碧、趙靈兒、林月如、李筱筠、林青兒、阿奴、蓋羅嬌、北丑皆以原文精確對上唯一角色鍵及其姓名。即使存在同名分身，仍只列原鍵。合計 100 人。未記錄不推定為 50 或 0。下一步在隔離遊戲對照有無新增紀錄的對話結果及另存重讀，確認遊戲是否重設或截斷。

## 0.6.3　主角戰鬥面板與開著遊戲讀槽

- SSWS V19 的 `Roles` 主角行有 `maxhp`、`maxmp`、`level`、`exp`、六維及四系。截圖的 5 級、13760 生命、7840 內力及 220 經驗可在樣本核對。未發現三個獨立的面板存檔欄位。
- 靜態檢查原版及主角 900 基底。`RolePanelUI`、`TeamRoleItemUI` 的 `Refresh` 和 `Refresh2` 使用 `Role.get_Attack`、`Role.get_Defence` 和 `Defencep`。`Role.get_Defence` 呼叫 `GetdefenceDescAttack`，把減傷率 p 寫到 `Defencep`。韌性取 `int(maxhp / (1 - p) / 30)`，面板防禦取 `int(p * 100)`。反推採百萬分之一為單位，取能對應目標整數的最低率。這是編輯器輸入精度，不能還原原始浮點值。
- `BattleField.SetRoleBattleValue` 呼叫角色的 `SetRoleBattleValue`。`AttackLogic.GetAttackResult` 及 `GetAttackResult_AttackAnalog` 使用 `attackValue`，分別加半額與全額至兩個攻擊項。減傷使用戰鬥防禦值經 `defenceDescAttack` 換算，再加 `EquipmentDefencePercent`。修改器保留原計算，以目標攻擊減自然攻擊的差補入固定加成，以目標減傷率減初始基礎減傷率設定後一項。狀態與戰鬥修正仍能改變最終結果。
- 開著遊戲時曾成功以唯讀權限取得 `save0`、`moddata.xml` 與 `SSWS.xml` 的單槽核對用分享模式。這僅代表當時可以讀取。`SavePanelUI.GetSaveItem` 以 `SaveManager.GetSaveForList` 建立清單，點選後再經 `SaveManager.GetSave` 讀檔，交由 `RuntimeData.Load` 還原。角色、銀兩和背包等單槽變更預期可在重讀該槽後生效。舊當局繼續存檔可能覆蓋變更。尚未在正式遊戲寫入或驗證當局效果。

## 0.6.0　武功、秘籍與測試包

- SSWS V19 的外功、內功和特殊技能分別以 `skills.xml/skill`、`internal_skills.xml/internal_skill` 和 `special_skills.xml/special_skill` 定義。個人所學用 `sk`、`i`、`sp`。範本的 `unique` 屬於母招，獨立特殊技能另有定義表。原有名稱可能另被腳本引用。
- 這份資料的 `items.xml` 可見「罗汉拳谱」用 `skill`、「圣火令」用 `internalskill`，皆為類別 4、參數為原名及等級。「青莲诗集」用 `specialskill`，類別 6 且僅填原名。製作時取相同結構、無額外條件的單效果範本。實際學習限制尚待遊戲核對。
- 工具掃描各槽、共用解鎖與可辨識的明文物品、武功、人物、奧義及劇情引用。Lua 自訂邏輯、非明文地圖與劇情資料無法完整查驗。腳本索引保留原狀，實際遊戲是否採納更新需透過另存重讀確認。
- 依 [Microsoft 的 Windows Sandbox 設定說明](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file)，以唯讀資料夾映射測試包。登入命令只複製資料及開啟沙箱檔案總管。目標主機找不到 Windows Sandbox 執行檔和套件。已核對輸出 XML 和遊戲檔案，沒有執行沙箱或 Unity。

## 先判斷遊戲引擎

**Unity 5.2.4f1，採 Mono 執行環境。** `金庸群侠传X_Data/mainData` 的位移 `0x14` 可讀到版本字串 `5.2.4f1`，同目錄附有 `Mono/mono.dll`。`Managed/Assembly-CSharp.dll` 的 .NET 組件參考包含 `UnityEngine`、`UnityEngine.UI`、`System.Xml`。以上證據取自安裝檔本身，另有舊日誌可供交叉核對。

引擎確認後再選資料入口。遊戲邏輯使用託管組件，三份進度可直接解析 XML。製作離線工具不需安裝 Unity 編輯器，也不必載入遊戲 DLL。

## 0.5.0 社群編輯器整合

查閱 [JYX MOD 物品編輯器](https://github.com/Mikessking/jyx-mod-item-editor) 的 `item_editor.py` 與 MIT 授權。C# 版沿用其範本、條件、圖示引用與索引登記做法。發行包附原授權聲明。物品名稱是引用鍵，僅允許在新建副本中改名及移除新品。

本機 567 筆道具含 84 件兵器，7 個附帶外功容器與 1 個特殊技能容器。真．瀝泉神槍同時附帶岳家槍法與武穆兵法。工具保留原文鍵，新增時比對現有武學表。社群工具的數量條件以 0 至 6 選擇持有範圍，V19 沒有同類原始樣本，遊戲內適用性仍待驗證。

## 0.4.0 主角屬性

- 讀取 `金庸群侠传X_Data/Managed/Assembly-CSharp.dll` 的中介語言。原版 SHA-256 為 `9CEF7A806CE9A24D4B912D5A7258050CDE046027A74652B5B13139FEA690C763`。本機樣本角色鍵為「主角」，顯示名為「小虾米」。限制判斷採用角色鍵和當前模組 SSWS、版本 19。
- `GameSaveRole.GenerateRole`、`Create(Role)` 及一般升級會以 `Min(3000, MAX_ATTRIBUTE)` 取得上限，戰鬥升級使用傳入上限。全域設定還用於戰鬥，保留原始讀取，只改個別角色適用值。存檔所見 200 無法單獨證明全域固定上限。
- 另核對兩個配點面板、快速加點、物品、劇情和隊伍屬性。隊伍迴圈每位角色重新判斷。角色面板在原顯示後附上 `AttributesFinal[attribute]`，生命和內力的顯示路徑不變。
- 樣本原諒帽為悟性 +8,888。基值 200 的直接合計為 9,088，若加成受 3,000 限制則為 3,200。離線表不預判天賦倍率和場景條件。程式路徑與資料表證據均待遊戲實際讀檔驗收。

## 0.3.0 追加查核

以下依同一版組件的靜態分支、V19 明文表和隔離進度往返核對。尚未啟動遊戲。

- `RuntimeData.getHaogan/addHaogan` 對應本槽 `k` 節點的 `HAOGAN` 原文鍵，`get_Daode/set_Daode` 對應獨立的 `daode`。角色表也含計數用模板，因此人物採用唯一角色鍵、明文劇情動作或條件相符且排除已知計數的交集。門派目前核對到 `HAOGAN神水宫道德`。原始 112 不能按百分制截斷。下一步用同槽對話前後及未選隊員查驗。
- `GameSave.XiangziItems` 使用與背包相同的數量和詞綴結構。依 `RuntimeData.addItem/xiangziAddItem` 的載入分支，移入後同一堆疊不得超過 999999。相同鍵和詞綴的裝備可能被合併。總容量仍來自模組設定，存入前由玩家輸入顯示的容量。下一步以遊戲實際存取各一件，重讀比對總數與單件詞綴。
- `SSWS/moddata.xml` 的 `kv[k=yuanbao]` 與同檔 `s[k=武學原文鍵]` 是跨槽紀錄。共用解鎖採 10 與紀錄中的較大值。內外功同名時無法分別定址，兩表需同時可核對。下一步從兩份進度各核對餘額和練功上限，再以殘章、消費與重啟對照。
- `grow_templates.xml` 配合 `Role.get_wuxue` 的公式可精確反算等級。主角模板成長 22，等級 10、11 分別得到 320、342。工具不建立獨立的武學常識欄位。
- 隔離副本在原表基礎上變更 `items.xml`、`skills.xml` 或 `internal_skills.xml`。不改原安裝、`index.xml` 或 Unity 設定。用副本讀寫定義、加入背包、穿戴和還原，只能證明 XML 之間的引用關係。遊戲冷啟動後是否載入變更仍未確認。

## 0.2.0 追加查核

本機 `Assembly-CSharp.dll` 的 SHA-256 為 `9CEF7A806CE9A24D4B912D5A7258050CDE046027A74652B5B13139FEA690C763`。以本機 .NET 工具附帶的 Mono.Cecil 唯讀檢視中繼資料、常數與方法分支，修改器沒有新增該依賴。以下結論限此組件與手上 SSWS V19 資料表。尚未執行遊戲，模組腳本及執行階段設定可能改變結果。

### 角色養成

- `CommonSettings.LevelupExp` 以第 0 級門檻 0 起算，每級計算「20 × 本級 ＋ 1.1 × 前級門檻」，每一步截去小數。`Role.AddExp`、`AddExp_Battle` 在經驗大於門檻後再檢查等級等限制。自然升級路徑把剩餘點數加 2，`LeftPointPanelUI.AddShenfa` 有扣 1 的路徑。編輯器直接改等級時不補發獎勵。
- `Role.get_wuxue` 的武學常識為 100 加上等級乘成長模板的 `wuxue`。`GetTotalWuxueCost` 和 `Resource.GetTalentCost` 使用自身天賦和資源說明中 `#` 前的成本。缺少可判讀的資料時不算剩餘值。
- `Role.GetTriggers` 的列舉器讀取穿戴物定義、單件詞綴和已學內外功，對武學效果查等級。頁面列出相符的四系原始加成，不把加成灌回基值。`ModData.GetSkillMaxLevel` 以 10 與共用值中較大者為解鎖值。`SkillBox.get_MaxLevel` 另考慮個人等級和 Lua 上限。不能依共用紀錄直接截斷既有個人等級。

### 時間與分支

- `TriggerLogic.judgeCondition` 的 `exceed_day` 內建分支從 `0001-01-01 10:00:00` 計算經過時間，比較 `TimeSpan.Days > N`。40 日的條件要到第 41 個完整日才改變。主程式另有 Lua 分派入口。工具只列出判斷改變的時間，無法保證玩家一定進入該分支。
- `RuntimeData.AddTimeKeyStory` 在進度寫入 `TIMEKEY_` 加原文鍵，值為「起算時間#天數#後續事件」。`CheckTimeFlags` 比較 `TimeSpan.TotalDays > N`，故在存檔的秒精度下，最早是起點加 N 天再加一秒。日期字串依當地格式產生。工具接受年在前的明確格式，拒絕有月日歧義的日期。三槽均沒有「長安一夢」起算紀錄，該項只用合成樣本驗證。
- `globaltrigger.xml` 有 35 筆、`storys.xml` 有 18 筆 `exceed_day`。後者另含 7 筆 `SET_TIME_KEY`。同一劇情的不同來源與前置分開計數。表列範圍不包括其他 Lua 判斷、時辰限定或所有可能受跨日影響的遊戲系統。

### 道具、儲物箱與隔離

- `GameSave.GameItems` 的 XML 元素名為 `i`，`XiangziItems` 沿用欄位名稱。兩者都使用 `GameSaveItem` 的 `n`、`c` 及 `t`。另有 `Roles/Follows/Temps` 下的 `e`。存取流程在 `RuntimeData.Save/Load` 與 `xiangziAddItem`。儲物箱總量採各筆數量求和，最大量由 `LuaManager.GetConfigInt` 提供。本機三槽均無箱內物品，先只做查閱和名稱鍵掃描。
- Windows 版 `CommonSettings.get_persistentDataPath` 用啟動工作目錄下的 `gamedata`。`SaveManager` 依目前模組選擇存檔目錄，`ModData` 另使用模組的 `moddata.xml`，`GlobalData` 使用 `gamedata/global.xml`。`Configer` 還會呼叫 Unity `PlayerPrefs`。同帳號僅改工作目錄不足以隔離設定。
- `ModSelectUI.RefreshLocal` 從 modcache 取模組描述。`AssetBundleManager.LoadModResources` 透過本地 `index.xml` 列出路徑。`ModEditorResourceManager.LoadXmlText/GetXml` 與 `ResourceManager.LoadResource<Item>` 指向 `Scripts/items.xml` 的 `root/item`。`Item.get_PK` 使用名稱。一般本地載入路徑未見相同的 MD5 比對，下載更新路徑 `ModItemUI.OnDownload` 會核對雜湊並可能覆寫本地內容。現階段不改索引，不斷言已通過遊戲驗證。
- 下一次實驗需將工作目錄、使用者設定與正式安裝隔離。保留複本的 SSWS 鍵並離線測試。先在複本只改既有物品的可見說明，冷啟動核對，再以新名稱驗證一藥一飾的使用、換裝、另存重讀和退場。

### 組件可辨識的資料分工

初查讀取 PE 中繼資料，實作時另唯讀查看相關方法的 IL，均未執行遊戲程式碼。型別和欄位能支持資料分層，但不足以判定遊戲會如何結算。

| 型別 | 本機可見證據 | 功能判斷 |
|---|---|---|
| `GameSave` | `Roles/Follows/Temps`、`GameItems/XiangziItems`、`KeyValues/BattleKeyValues` | 正式隊員、跟隨者、暫存人物，以及背包和箱子各有容器。未見的容器須補樣本 |
| `GameSaveRole`、`Role` | 前者有整數 `leftpoint/exp/level`、六維與四系，後者另有 `hp/mp`、`AttributesFinal`、`get_wuxue`、`GetTotalWuxueCost` | 剩餘點數、武學常識、角色經驗與戰鬥結果分開。沒有獨立熟練度欄位的直接證據 |
| `GameSaveRoleSkill` | `name` 加上三個整數 `equipped/level/exp`。`SkillInstance`、`InternalSkillInstance` 均見 `TryAddExp` | 逐門修練是可查方向。`equipped` 為整數，先測不同值與實際啟用關係 |
| `GameSaveItem`、`ItemInstance`、`Item` | 存檔物品有 `name/triggers/count`，實例有 `AdditionTriggers`，定義另列 `desc/pic/price/Requires/Triggers/Cooldown` | 單件附加詞綴有樣本支持。新品的名稱、圖示及基礎效果需先驗證遊戲端定義 |
| `GlobalSave`、`GlobalSkillMaxLevel` | `Nicks/KeyValues/SkillMaxLevels`、`key/value` | 共用上限有型別依據，仍需對照殘章使用前後的實際數值 |
| `RuntimeData`、`GameSave` | `get_Date`、`AddTimeKeyStory`、`CheckTimeFlags`、`GetTimeByKey`，另有 `AddRealTimeFlag` | 遊戲日曆、事件起算和現實時間可能不同。不得批次平移所有時間鍵 |

### 0.1.0 開發時追加的本機查證

- `SkillBox.get_IsUsed` 比較 `equipped > 0`。`Role.SetEquippedInternalSkill` 有逐一寫 0、對選定者寫 1 的操作。工具在明確換主修時才重設其他內功，單改經驗保留 20 等非標準舊值。
- `GameSaveRoleSkill.GenerateSkill/GenerateInternalSkill` 會讀取等級、經驗與啟用欄，且查詢各自的最高等級設定。`GenerateSpecialSkill` 只複製名稱與啟用值，未看到其載入等級或經驗。
- `GameSaveRole.GenerateRole` 讀取 `leftpoint`、`exp`、`maxhp`、`maxmp` 及各屬性，也有 `get_MAX_ATTRIBUTE` 呼叫。不能保證編輯後遊戲會保留任意高值。
- `RuntimeData.get_Date`、`set_Date` 與 `GetSaveInformation` 可見日期解析、格式化及摘要產生。三份進度的日期均等於摘要第三段。編輯器只同步這兩處。`SaveManager.get_SaveDir` 依賴目前模組及 `persistentDataPath`，尚未確認測試遊戲的所有寫入位置均隔離。

### 自創物品的優先調查

`SSWS/index.xml` 對 `Scripts/items.xml` 記錄的 hash 為 `829a8ac211749f1a2e53f73739630aa1`。本機該檔 MD5 為 `749dcfb1dca5b45abb59d6d1cd3520e0`。逐一比對索引下全部 21 個 `Scripts/` 檔案的原始位元組，17 個符合。差異為 `items.xml`、`maps.xml`、`storysCG.xml`、`storysPY.xml`。

這是比對差異，尚無證據可推斷遊戲會拒載、覆寫或忽略檔案。先在隔離安裝中核對現有道具說明，再只變更一個可見的說明字串，完整重啟後對照畫面與磁碟。確認生效來源後才測新名稱。保留原始索引與玩家現有表，不能拿索引當成重建原檔的來源。

## 調查範圍

2026-12-14 唯讀檢查使用者指定的 Windows 安裝資料夾 `金庸群俠傳X 紳士版`。遊戲入口為 `金庸群侠传X.exe`。本機文字與資料鍵以簡中為主，擬以繁中呈現介面，保留原文名稱與識別碼。沒有獨立 DLC 的確認資料。

| 證據 | 可確認的事 | 不能據此推定的事 |
|---|---|---|
| `gamedata/modcache/SSWS.xml` | 名稱「绅士武侠无双版」、鍵 `SSWS`、版本 `19`、日期 2019-05-04，描述要求主程式 V19 | 主程式是否確為指定發行組合、其他同名版本能否共用 |
| `SSWS/Mod.xml` | 內層寫的是 `develop` 與本機除錯範本 1.0 | 不能拿 1.0 覆蓋外層模組版本 |
| `金庸群侠传X_Data/output_log.txt` | 包內舊日誌顯示 Unity 5.2.4f1，路徑來自其他位置 | 當前玩家是否啟動過此包、是否建立下列存檔 |
| `SSWS/saves/save0` 至 `save2` | 三個無副檔名的 UTF-8 明文 XML，根為 `gamesave` | 檔名尾數和遊戲選單編號、手動與自動存檔的對應 |
| `SSWS/moddata.xml` | 根為 `globalsave`，有元寶、稱號、技能名稱、`last_save_index`、`save` 等 | 各鍵的計算方法、哪種寫入會連動索引 |
| `gamedata/moddata.xml` | 亦名 `moddata.xml`，這份僅有空的 `globalsave` | 不可與模組內的同名檔案混用 |

下文的 `SSWS/` 位於 `gamedata/modcache/`。這些都是現有包內樣本，來源玩家與生成方式未確認。沒有啟動遊戲、進行修改或產生新進度。

### 樣本指紋

| 樣本 | 位元組 | 進度摘要 | 隊員／背包列／根層 k／戰鬥 b | SHA-256 前 16 碼 |
|---|---:|---|---|---|
| `save0` | 11,056 | 小虾米、神水宫、0001-02-19 14 時、主角等級 10 | 3／13／191／7 | `A8F83BE440E7520A` |
| `save1` | 11,056 | 與 save0 完全同內容，檔名與檔案時間不同 | 3／13／191／7 | `A8F83BE440E7520A` |
| `save2` | 1,692 | 小虾米、小村、0001-01-01 12 時、主角等級 1 | 1／3／24／0 | `16DBE486640A8D21` |
| `SSWS/moddata.xml` | 546 | 元寶 0、3 筆 n、4 筆 s | 跨槽候選 | `53A073DFD735EB11` |

`save0` 和 `save1` 的完整 SHA-256 相同，內部 UUID 也相同。選槽應以模組與完整檔案路徑識別，再比對完整內容。兩者可以測選錯槽，無法代替「自然再次存檔」的實驗。`save2` 不是從 `save0` 只改一項而來。

模組清單 `SSWS.xml` 的 SHA-256 前 16 碼為 `18C264BEA994DADA`，遊戲 `Managed/Assembly-CSharp.dll` 為 `9CEF7A806CE9A24D`。短碼僅供人員核對，未來提交檢查應使用完整雜湊。文件不收錄玩家 UUID、存檔全文或遊戲資源。

## 存檔結構和容易判錯的地方

| 路徑或資料 | 觀察 | 設計影響與下一個實驗 |
|---|---|---|
| `gamesave/@information` | 有以 # 分隔的頭像、名字、時間、地點、模式、稱號等文字 | 與 `k` 及隊伍交叉顯示。自然改稱號、換地圖後另存，驗證摘要哪些欄要同步 |
| `gamesave/Roles` | 主角鍵為「主角」，名字為「小虾米」。`save0` 另有田青文和阿福 | 顯示名與鍵分開。用同名的阿福模板比對，重複實例不能按名字合併 |
| `Roles` 屬性 | `maxhp/maxmp`、六維、四系、`level/exp/leftpoint`、`grow_template/talent` 等。主角兩份進度的 `maxhp` 為 99,060 和 200 | 未見可當作當前生命的對應屬性。高值原樣保留，分測加點、升級與換裝 |
| `Roles/sk、Roles/i、Roles/sp` | `save0` 全隊分別 7、5、3 列，`equipped` 見 0、1、20，部分 `sp` 等級為 0 | 不把非零當成啟用。切換內功、開關外功、修練升級各取一組對照 |
| `gamesave/i`、`Roles/e`、`i/t` | 根層 `i` 有名稱與數量，角色內的 `i` 卻記武學。背包的银手镯有六筆附加效果，另有隊員穿戴的 `e` | 依父節點分流。換裝前後追蹤單件詞綴、數量與裝備去向 |
| `k[@k='money']`、`kv[@k='yuanbao']` | 本槽銀兩候選分別為 1,007,450 和 100。模組共用檔有元寶 0 | 以普通商店交易、共用貨幣變動及兩槽重讀驗證歸屬 |
| `k` 的 `daode`、`menpai`、`HAOGAN…` | `save0` 有 59 個 HAOGAN 前綴鍵，包含人名與「神水宫道德」等非個人資料。`save2` 僅有 4 個，未見 `daode` | 缺欄不填 0。比對人物、門派及其他狀態實際變動，未分類的鍵保留原文 |
| `date/currentBigMap/location.大地图/prevStory` | `save2` 當前地圖為小村，另一位置鍵為南贤居 | 目前地圖、返回點與劇情上下文分開驗證，不能只改文字 |
| `k`、`b`、`newbieTask`、`log` | 包含選項結果、戰鬥、任務與日誌等紀錄，值可含 #、win、lose | 比對接任務、滿足條件、交付與領獎四個時點。不能把所有 # 後數字視為次數 |
| `globalsave/n、s、kv` | 有稱號名稱、武學名稱與數字、進度索引和統計 | 先測切換稱號、武學解鎖和存入不同槽。共用上限與本人的武學等級分列 |

## 本機圖鑑能支援什麼

統計 `SSWS/Scripts/` 各 XML 根下的直接子元素，天賦另依 `resource.xml` 鍵名前綴篩選。這是表列筆數。能否加入、學會、裝備或觸發仍取決於本局及遊戲規則。

| 檔案 | 筆數 | 用途與限制 |
|---|---:|---|
| `roles.xml`、`grow_templates.xml` | 919、21 | 角色模板與成長。三個「阿福」的鍵為 `阿福`、`阿福1`、`超级阿福` |
| `skills.xml`、`internal_skills.xml`、`special_skills.xml` | 279、116、48 | 外功、內功、特殊技能分表。保留原文名稱及類型 |
| `aoyis.xml` | 216 | 30 組名稱重複。冰凛嵩山可見不同起手武功，純靠名稱不能唯一定位 |
| `resource.xml` 中 `天赋.` | 184 | 說明文字候選。數字前綴、實際成本與是否可學須另驗 |
| `items.xml`、`item_triggers.xml`、`shops.xml` | 567、5、15 | 物品、效果規則、店鋪。小還丹物品表價 50，洛陽商店列價 150，不能拿表價推算實際交易 |
| `menpai.xml`、`newbie.xml`、`storys.xml` | 13、6、4,209 | 門派、新手任務、可讀故事。`should_finish`、`in_team`、`have_item`、`exceed_day` 等只代表局部條件 |
| `battles.xml`、`towers.xml`、`globaltrigger.xml` | 825、9、41 | 戰鬥、挑戰與觸發規則。表內定義與本局完成紀錄分開 |

`maps.xml`、`storysCG.xml`、`storysPY.xml` 本機內容無法直接當明文 XML 解析，`animations.xml` 為空。沒有完整地圖與劇情覆蓋證據。缺表時仍要能開啟存檔、辨認未知資料，不藉此修改遊戲資源。

### 值得直接用來驗收的反例

- **熟練度**　`resource.xml` 第 1381 行「武学奇才」明列經驗成長、技能與裝備給予的兵器熟練度及屬性加成。`skills.xml` 第 53 行「南山刀法」在 10 級列出耍刀技巧加成。分測刀法基值、練功和換裝，不能先把熟練度當成每招經驗。
- **上限衝突**　`save0` 主角「基本内功」等級 15，`SSWS/moddata.xml` 的同名 `s` 值 11。單看共用值無法裁定角色等級是否合法。
- **單件與同款**　`items.xml` 第 650 行的「银手镯」有心眼通明和攻防效果。`save0` 另有六筆 `t`，含銳眼。移除單件附加天賦後仍要保留共用來源。
- **兩類計時**　`storys.xml` 第 3352 行「长安一梦」有 `SET_TIME_KEY` 與參數 15，第 16322–16326 行的大輪寺分支有 `exceed_day` 60、40 和未完成條件。兩者是否以同一日期起算仍待實測。
- **同名奧義**　`aoyis.xml` 的兩條「冰凛嵩山」以不同劍法起手，互列另一門劍法及寒冰真氣，等級欄均列 10，機率欄為 0.3。應逐條顯示。

- **新手買藥**　`newbie.xml` 的「购买物品」檢查 `original_新手引导.买药继续`，`storys.xml` 該節點含給予小還丹 5 顆的動作。直接把背包改成 5 顆無法證明完成了該節點。
- **上限與啟用**　`resource_suggesttips.xml` 第 1、22、55、62 條分別提到單一內功、內外功格數、殘章上限、武學啟用。提示中有外功 10、內功 5、上限 20 等數字，必須驗證 V19 實際規則後才可作為限制。
- **天賦來源**　第 27、28、66 條提到內功、裝備與武學常識。卸裝或切換內功時消失的天賦不得直接存回角色自身。
- **時間與共用進度**　第 19、26、57、58、73 條提到移動耗時、事件期限、NPC 成長、跨周目儲物箱與共用元寶。已從組件定位儲物箱，缺有內容的實際樣本。

### 複查方式

以 XML 根下直接元素為分母，排除註解。`special_skills.xml` 為 48 個元素加 3 個註解，`storys.xml` 為 4,209 加 119，`battles.xml` 為 825 加 7。`save2` 的 `/gamesave/b` 筆數為 0。索引核對以 `index.xml` 中 `url` 以 `Scripts/` 開頭的列為準，逐檔算 MD5，僅用於比對既有索引。

## 原作與同類工具參考

| 來源 | 採用的觀點 | 適用限制 |
|---|---|---|
| [漢家松鼠原作發布帖](https://tiexuedanxin.net/t/topic/106084) | 同伴、天賦、武學和劇情抉擇是玩家主要操作 | 2013 年早期 Beta，無法證明 V19 格式與容量 |
| [jakieljl 存檔修改器 1.6.4 原帖](https://game.ali213.net/thread-5926966-1-1.html) | 角色、兩種貨幣、內外功、天賦、物品與配置。學會後還要檢查是否啟用 | 作者列舉其他 PC 版本。未取得本安裝包相容證據 |
| [泰銀劍的物品與天賦更新說明](https://game.ali213.net/thread-6891024-1-1.html) | 模組不同時，圖鑑也要分版本 | 針對其他模組版本。此專案只採用本機表，不套用其補丁 |

另依根目錄 [設計指南](../遊戲修改器設計與建立指南.md) 第 3 至 6 節與 [開發回顧](../SailingEraRetrospective.md) 01–11、18–29 的查證方法規劃。其他遊戲的數值與寫入規則不沿用。
