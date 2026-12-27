# 鸿蒙与 Android 文档批注恢复

## 中断后怎样找回批注

在同一设备上重新打开那份 PDF、Word 或 PowerPoint 原件。文件可以改名或移动，内容和文件类型需保持一致。看到「恢复批注」时先核对改动页数。

- **恢复批注**会载入上次保留的改动。翻到写过字或擦过笔迹的页面检查位置，然后另存一份带批注的 PDF。
- **取消**会中止这次打开，保留恢复副本。在鸿蒙上切换文档时，之前的文档也会保留。
- **放弃修改**会移除这份恢复副本。鸿蒙已有的正式归档仍可用。新文档渲染失败或未完成打开时，鸿蒙保留副本。
- 看到恢复副本不可用的提醒时，**离开当前文档前手动另存 PDF**。密码文件和无法确认保护状态的旧文档不自动保存新增批注。

两端约每 400 毫秒合并一次写入。系统在写入完成前结束进程时，最后几笔仍可能丢失。正文改动、临时整理的页面顺序和此前的撤销历史都不在恢复范围内。跨设备使用请传递另存的批注 PDF。设备本地的恢复文件和密钥不随白板云同步或设置迁移。

## 两端的保存方式

| 行为 | 鸿蒙 | Android |
| --- | --- | --- |
| 写入时机 | 遵循放映笔迹自动保存开关，默认开启。切后台时按最后收到的真实笔尖位置收笔，立即尝试写入。正常退出或切换文档时保存正式归档 | 抬笔后合并写入，暂停或关闭阅读器时立即把待写内容送入同一写入队列 |
| 恢复内容 | 按页保存可编辑笔迹和最后阅读页，恢复时重新标记改动页，包括擦空的页面 | 保存新增笔迹、局部擦除后保留的片段、图层和删除的原笔迹索引。恢复后跳至批注页，整组改动可一次撤销或重做 |
| 另存 PDF | 自动保存可用时先归档整份本地批注。否则只确认成功导出的页面及其写出版本，遗漏页和另存期间新增的修改仍需保存 | 通过完整另存确认同一版本的所有改动后清理副本。取消、失败、遗漏改动页或期间新增笔迹均保留副本 |
| 留存与大小 | 正式归档和待恢复副本分开，成功归档后清理已处理的副本。单份加密前最多 24 MiB，读取文件上限 34 MiB | 最多 5 份，7 天过期，读写时清理。单份加密前最多 8 MiB，涉及的页面最多 1,000 页，Word 最多 64 页 |
| 本地密钥 | [Asset Store Kit](https://developer.huawei.com/consumer/cn/doc/harmonyOS-guides/asset-store-kit-overview/) 保存随机密钥，仅在设备解锁时访问，禁止同步 | [Android Keystore](https://developer.android.com/privacy-and-security/keystore) 管理密钥，密文写入[免备份目录](https://developer.android.com/identity/data/autobackup) |

两端均使用 AES-256-GCM、12 字节随机初始向量和 16 字节认证标签，原子替换密文。恢复文件不保存文档密码、文件名、路径、原文或页面截图。无法访问密钥、密文校验失败、数据超限或写入失败时，停止本次写入并保留已有文件。请勿依赖重新安装应用来找回设备密钥。

## 避免把笔迹放错页面

1. **所有格式**都检查原件字节的 SHA-256、类型和页数。新版记录不接受缺页、重复页或超过文档范围的页号。
2. **Word** 还核对批注页渲染出的 JPEG 字节摘要。任意一页渲染失败或摘要不一致，整组批注停止套用。字体、分页算法或编码器变化都可能触发此保护。编辑正文前先另存批注 PDF。正文重排后停用原件的恢复记录。鸿蒙另存为 DOCX 时，如果新文件的内容摘要未对应任何旧归档，就可以为它建立独立归档。
3. **PDF** 核对原有可编辑笔迹所在页、标识及顺序，防止将删除操作套到另一笔上。旧笔迹无法完整解包时停用自动恢复。鸿蒙超过 Office 处理上限的 PDF 走系统阅读路径，单独标记此模式。鸿蒙用 [PDF Kit](https://developer.huawei.com/consumer/cn/doc/HarmonyOS-references/pdf-arkts-pdfservice/) 判断加密状态，Android 检查 PDF 的加密标记。
4. **Office** 校验包格式及主部件。旧 DOC 检查 [FibBase](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/26fb6c06-4e5c-4778-ab4e-edbf26a545bb)。旧 PPT、PPS 同时检查 [CurrentUserAtom](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-ppt/940d5700-e4d7-4fc0-ab48-fed5dbc48bc1) 和 [UserEditAtom](https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-ppt/3ffb3fab-95de-4873-98aa-d508fbbac981)，覆盖 PowerPoint 2002 的加密标志例外。无法确认保护状态只会禁用自动保存，查看能力仍取决于渲染器。

### 鸿蒙旧归档

沿用应用私有目录 `courseware/<原件摘要>.json`。旧版 `{count,bundle}` 记录继续读取，先检查清单、笔迹和采样点能否完整恢复。新版以 `ICK-COURSEWARE-2:` 开头，认证数据绑定相对路径，正式归档和 `.recovery` 副本不可互换。副本记录所依据的归档版本，正式归档记录已处理的副本版本，防止中断后重复恢复。

旧版 Word 缺少版式摘要，首次恢复前需人工确认版式。受保护文档如需密码，先在本机打开，再决定是否恢复旧的明文归档。选择「打开」会跳过旧批注并保留旧档。选择恢复后，只有在文档和页面已核对、新密文能完整回读时才替换旧档。新写的受保护文档批注仍需手动另存。

### Android 局部擦除

面积擦除会把一条自由笔笔迹切成零段或多段，保留各段的图层和绘制顺序。新版本可以直接读取旧的批注恢复文件。只删除整笔或在末尾追加时仍使用原记录格式。切开已有笔迹后，若留下的片段需要插入其他原笔迹之前，就在新增笔迹数之前写入 `-1` 标记，在数量之后按顺序记录各段在结果中的位置。读取时检查位置递增、没有重复且都在结果范围内。未改动的图形定义和笔迹直接从原件读取。旧版应用无法读取带插入位置的副本，回退版本前请先另存批注 PDF。

## 维护和复测

| 责任 | 鸿蒙 | Android |
| --- | --- | --- |
| 原件和保护状态 | [OfficeInkSource](../harmony/platform/src/main/ets/storage/OfficeInkSource.ts)、[PdfPageSource](../harmony/platform/src/main/ets/pdf/PdfPageSource.ets) | [PageInkSource](../android/app/src/main/java/hehs/inkcanvas/qiqi/PageInkSource.kt) |
| 页面、版本与恢复策略 | [CoursewareSession](../harmony/features/src/main/ets/courseware/CoursewareSession.ts)、[CoursewareRecovery](../harmony/features/src/main/ets/courseware/CoursewareRecovery.ts) | [PageInkDraft](../android/app/src/main/java/hehs/inkcanvas/qiqi/PageInkDraft.kt)、[PageInkRecovery](../android/app/src/main/java/hehs/inkcanvas/qiqi/PageInkRecovery.kt) |
| 密钥、读写与替换 | [CoursewareSeal](../harmony/platform/src/main/ets/storage/CoursewareSeal.ets)、[CoursewareVault](../harmony/platform/src/main/ets/storage/CoursewareVault.ets) | [PageInkStore](../android/app/src/main/java/hehs/inkcanvas/qiqi/PageInkStore.kt) |

[鸿蒙恢复测试](../parity/courseware-recovery.test.mjs)和 [Android 恢复测试](../android/app/src/test/java/hehs/inkcanvas/qiqi/PageInkRecoveryTest.kt)使用[同一批 8 份 Office 样本](../shared/courseware/fixtures/manifest.json)检查文件识别。能启用恢复只表明通过保存条件检查，文档解析质量另见 [Office 渲染评测](OFFICE-ENGINE.md)。本地回归使用模拟系统密钥接口或测试密钥。

```powershell
node --no-warnings --experimental-transform-types --experimental-loader ./parity/ts-resolve-loader.mjs --test parity/courseware-recovery.test.mjs parity/office-pdf.test.mjs parity/pdf-reading.test.mjs parity/office-open.test.mjs parity/harmony-ink-regression.test.mjs
pwsh -NoProfile -File tools/android-build.ps1 -UseProjectCache -Offline -Evidence
```

在[鸿蒙云真机](HARMONY-PLUGIN-INTEROP.md#云真机与构建验证)和 [Android 手机、平板](ANDROID-DEVICE.md)上使用测试副本复核以下行为。

- 在两页分别书写，擦空其中一页。切到后台、锁屏、解锁，模拟应用被系统回收，重新打开。确认已写入的内容和擦除结果均可恢复。
- Android 平板使用双页连续模式。把手掌放在左页，用笔在右页写字，再以面积擦横跨两页。确认没有多余的触摸笔迹，擦除能整次撤销和重做。中断并重新打开后，检查保留片段仍在原图层和文字上方的预期位置。
- Android 手机上分别打开 Word 和演示文稿，切换单指拖动与书写，试用笔侧键、笔尾和触屏橡皮。保持选项弹层打开时转屏，检查工具可达，另存后再打开批注 PDF 尝试单独擦除一个片段。
- 取消一次恢复，重开后选择恢复。另存过程中取消一次，再只导出部分改动页，最后完整另存并回读。检查新旧笔迹、图层和位置。
- 替换为同名不同内容的文件，或切换到损坏文件。检查批注没有串页，原会话仍可继续。编辑 Word 正文引起重排，检查旧笔迹未自动覆盖新页面。
- 用受保护 PDF、密钥暂不可用和存储空间不足的场景复测。检查没有新增明文恢复文件，旧副本未被覆盖，保存失败时仍可返回文档。
