# MathInk 手写公式识别研究工作流

该工具只在识别模型或算法设计迭代时手动运行。它不属于解决方案、应用启动、UI/UX 回归或日常构建流程。

评估输入是 InkML 中的 X/Y 矢量轨迹，与白板画布和公式输入面板交给识别器的 `MathInkStroke` 笔画路径一致。评估不把公式栅格化。

## 数据与清单

数据来源为 Google Research MathWriting 2024。excerpt 便于快速验证工作流，完整归档适合扩充训练集。数据放在仓库外的本地目录，清单只保存样本 ID、标签摘要和笔画引用。

从完整官方归档固定抽取较大的数据子集时，可手动运行 `Sample-MathWritingArchive.ps1`。默认抽取 5,000 条 train、1,000 条 synthetic、500 条 validation、500 条 test 和 5,000 条 symbols。样本按 SHA-256 ID 顺序固定选择，审计文件会记录各 split 数量及归档哈希。

```powershell
$archivePath = Join-Path $env:TEMP 'InkCanvas-MathWriting-Full/mathwriting-2024.tgz'
$sampleDirectory = Join-Path $env:TEMP 'InkCanvas-MathWriting-Full/sample-v1'
.\tools\math-ink-eval\Sample-MathWritingArchive.ps1 -ArchivePath $archivePath -OutputDirectory $sampleDirectory
$datasetRoot = Join-Path $sampleDirectory 'mathwriting-2024'
```

The sampler supports a larger official train subset when its local disk has room. The current archive contains 229,864 train formulas. This run keeps the fixed 500-formula validation and test counts while selecting the complete train split.

```powershell
$sampleDirectory = 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1'
.\tools\math-ink-eval\Sample-MathWritingArchive.ps1 `
    -ArchivePath $archivePath `
    -OutputDirectory $sampleDirectory `
    -TrainCount 229864 -SyntheticCount 5000 `
    -ValidationCount 500 -TestCount 500 -SymbolsCount 5000
```

若要扩大训练语料并复用原 validation/test 样本，可增加 train/synthetic 数量，保持 validation、test 和 symbols 数量不变。选择规则按样本 ID 哈希排序，因此增加训练数后已有 train 样本仍是新训练集的子集。

`prepare` 固定官方 train、synthetic、valid、test 分割，并从 `symbols.jsonl` 提取可用的训练符号笔画。若数据包提供 `synthetic-bboxes.jsonl`，工具还会依照 InkML 轨迹包围盒生成合成字形训练样本。符号训练和验证按标签及笔迹几何哈希去重，验证几何不会进入训练集。每次准备清单都会写入数据审计记录和归档 SHA-256。

当前训练器从符号训练清单生成归一化点云原型。默认每个标签最多保留 3 个代表样本，使用类内 medoid 和最远样本选择限制模型和推理开销。`train` 命令可传每类原型上限，范围为 1 到 16，也可传入旧分类器置信度阈值。仅当旧分类器最高分低于该阈值时才计算原型候选。阈值默认 1.0，表示总是计算。

## 手动运行

在 PowerShell 中先编译独立 CLI，再依次准备数据、运行基线、训练和验证。`$datasetRoot` 指向解压后的数据目录，内部可以直接包含 `train`、`symbols`、`valid`、`test` 文件夹，也可以包含 `mathwriting-2024-excerpt` 子文件夹。

```powershell
$datasetRoot = Join-Path $env:TEMP 'InkCanvas-MathWriting-Research'
$manifestDir = 'tools/math-ink-eval/manifests/mathwriting-2024-excerpt-v1'
$runRoot = 'tools/math-ink-eval/runs/prototype-training-v1'

dotnet build tools/math-ink-eval/MathInkEval.csproj -c Release
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll prepare $datasetRoot $manifestDir
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll baseline-validation $datasetRoot $manifestDir tools/math-ink-eval/runs/baseline-validation-v1
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll train $datasetRoot $manifestDir $runRoot 3
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll evaluate-symbols $datasetRoot $manifestDir "$runRoot/math-ink-symbols-v1.json" tools/math-ink-eval/runs/symbol-prototypes-v1
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll validate $datasetRoot $manifestDir "$runRoot/math-ink-symbols-v1.json" tools/math-ink-eval/runs/formula-validation-v1
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll compare tools/math-ink-eval/runs/baseline-validation-v1/baseline.json tools/math-ink-eval/runs/formula-validation-v1/evaluation.json tools/math-ink-eval/runs/validation-comparison-v1.json
```

扩大训练集时可用 `Prepare-MathWritingIteration.py` 只生成 train、synthetic 与固定 validation 清单。它核对验证清单哈希，并且不打开 test InkML。将 `--fixed-validation-manifest` 指向第一次建立的 validation 清单，保证后续实验复用完全相同的矢量样本。

```powershell
python tools/math-ink-eval/Prepare-MathWritingIteration.py `
    --dataset-root 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/mathwriting-2024' `
    --fixed-validation-manifest (Join-Path $env:TEMP 'InkCanvas-MathWriting-Full/sample-100k-joined/manifests-bbox-v1/expressions-validation.jsonl') `
    --output-directory 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/manifests-v1'
```

清单准备过程还会生成带归档和清单哈希审计的 `normalized-training-labels.jsonl`。后续 n‑gram 训练传入 `--labels-cache` 可复用这些标签，避免再次扫描 InkML 文件。`--exclude-synthetic` 可在 synthetic 抽样尚未解包时先用完整官方 train 迭代，审计文件会注明 synthetic 未加入本轮训练。

若已获得 MathWriting 归档的 `synthetic-bboxes.jsonl`，可从其 `normalizedLabel` 字段固定抽样合成公式标签，并把它们加入现有 train-only manifest。抽样清单按归档 SHA-256、bbox 行号和标签确定，输出包含源文件、训练清单与标签缓存哈希，不打开 validation 以外的 holdout split。

```powershell
python tools/math-ink-eval/Extend-MathWritingTrainingWithBboxes.py `
    --base-manifest 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/manifests-trainonly-v1/expressions-train.jsonl' `
    --base-labels-cache 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/manifests-trainonly-v1/normalized-training-labels.jsonl' `
    --synthetic-bboxes 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/mathwriting-2024/synthetic-bboxes.jsonl' `
    --output-directory 'D:/InkCanvasResearch/MathWriting/sample-fulltrain-v1/manifests-with-synthetic-v1' `
    --sample-count 5000
```

验证集用于筛选实现和参数。脚本的 `-FinalTest` 只有在候选通过所有验证门槛后才会用官方 test split 做一次最终评估。

```powershell
$comparison = Get-Content tools/math-ink-eval/runs/validation-comparison-v1.json -Raw | ConvertFrom-Json
if ($comparison.accepted) {
    dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll baseline $datasetRoot $manifestDir tools/math-ink-eval/runs/baseline-test-v1
    dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll evaluate $datasetRoot $manifestDir "$runRoot/math-ink-symbols-v1.json" tools/math-ink-eval/runs/prototype-test-v1
}
```

也可以调用 `tools/math-ink-eval/Invoke-MathInkResearch.ps1` 执行相同的手动流程。`-FinalTest` 只在候选通过全部验证门槛后追加 test split 评估。脚本没有构建事件、文件监视器或 UI 调用方。

## ONNX 参考模型对照

`Benchmark-MathWritingOnnx.py` 能对本地 ONNX stroke-to-LaTeX 模型运行同一 validation manifest。它从 InkML 的矢量轨迹按 `recognizer/data.py` 的距离场笔迹渲染逻辑生成图像，再通过 ONNX Runtime beam search 输出候选。`score-predictions` 和 `score-manifest` 会报告 MathML exact match、覆盖率及整套数据上的 LaTeX token exact-match。95% 目标按 LaTeX token exact-match 计算，未被 MathML parser 支持的标签仍参与该准确率统计。`Rerank-MathInkOnnx.py` 用固定公式训练清单生成最高十元的轻量 n‑gram 统计并重排 beam 输出，只用于训练迭代验证。`--length-weight` 可调公式长度偏置，默认值 0 保持原排序分数。

`Fuse-MathInkViews.py` 可合并同一矢量笔画在不同距离场尺度下的 beam 候选，支持概率融合和基于多视图候选共识的轻量排序。`Train-MathInkReranker.py` 支持 8 特征逻辑回归及浅层梯度提升树，`Apply-MathInkReranker.py` 不依赖 scikit-learn 即可运行两种小模型。候选特征包括识别器分数、n‑gram 概率、公式长度、命令与结构符号比例、beam 名次、解析有效性及多视图支持数。该步骤不改变基础识别网络。

`Rerank-MathInkOnnx.py` 会报告语言模型训练耗时和每条公式的重排均值与 p95，并把重排耗时加到识别候选原有的 `Milliseconds` 字段中，便于按端到端成本比较候选。`--smoothing-method witten-bell` 可对照自适应上下文平滑，`--minimum-ngram-count` 可剪除低频高阶 n‑gram 并保留 unigram 兜底，`--length-weights` 可在一次训练中比较多种长度校正，`--model-output` 可导出带 SHA‑256 的 gzip 模型用于核算实际存储体积。

`--parseability-report` 可读取 `score-manifest` 生成的 `evaluation.json`，将每个候选的 `IsParseable` 状态映射回同 ID、同候选集合的预测文件。`--parseability-weights` 会给可解析候选加分，只用于固定 validation 上的离线参数比较。计时时必须把候选语法检查耗时纳入端到端延迟，且运行时无法提供相同 `IsParseable` 标签时不能复用该项验证分数。

训练候选的标签通过 `score-manifest` 计算。训练特征清单与评估标签清单必须逐样本一致。将训练公式划成互不重叠的候选预测子集和语言模型子集，可避免候选自己的标签进入 n‑gram 特征。训练监督重排器时只使用 training split，之后才使用固定 validation split 比较。`evaluation.json` 保存逐候选 LaTeX token exact-match、MathML exact-match、解析标记、清单 SHA‑256、预测文件 SHA‑256、模型 SHA‑256 及错误明细。训练器默认使用逻辑回归。可加入 `--algorithm gradient-boosted-trees` 对比 64 棵、最大深度 2 的树模型。

```powershell
$rankerRoot = Join-Path $env:TEMP 'InkCanvas-MathWriting-Full/supervised-ranker-v1'
$rankerCandidates = Join-Path $rankerRoot 'training-candidates.jsonl'
$rankerLabels = Join-Path $rankerRoot 'training-labels'
$rankerModel = Join-Path $rankerRoot 'mathink-candidate-ranker-v1.json'

python tools/math-ink-eval/Benchmark-MathWritingOnnx.py `
    --dataset-root $datasetRoot `
    --manifest (Join-Path $rankerRoot 'training-manifest.jsonl') `
    --model-dir $modelDirectory `
    --model-archive $modelArchive `
    --output (Join-Path $rankerRoot 'training-predictions.jsonl') `
    --beam 5 --threads 1
python tools/math-ink-eval/Rerank-MathInkOnnx.py `
    --dataset-root $datasetRoot `
    --training-manifest (Join-Path $rankerRoot 'reranker-language-manifest.jsonl') `
    --predictions (Join-Path $rankerRoot 'training-predictions.jsonl') `
    --output $rankerCandidates --weight 0 --order 7
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll `
    score-manifest $datasetRoot `
    (Join-Path $rankerRoot 'training-manifest.jsonl') training `
    $rankerCandidates $rankerLabels
python tools/math-ink-eval/Train-MathInkReranker.py `
    --predictions $rankerCandidates `
    --labels (Join-Path $rankerLabels 'evaluation.json') `
    --output $rankerModel
```

Use the training manifest for n‑gram scoring of training candidates and the complete training manifest for validation candidates. `Apply-MathInkReranker.py` reports its own mean and p95 CPU cost so the scorer overhead can be considered alongside the recognizer latency.

Apply the ranker to validation candidates only after obtaining their parser-validity flags with `score-manifest`. The report must use the same validation manifest and preserve candidate ordering.

```powershell
$validationCandidates = Join-Path $rankerRoot 'validation-candidates.jsonl'
$validationLabels = Join-Path $rankerRoot 'validation-parseability'
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll `
    score-manifest $datasetRoot `
    (Join-Path $manifestDir 'expressions-validation.jsonl') validation `
    $validationCandidates $validationLabels
python tools/math-ink-eval/Apply-MathInkReranker.py `
    --model $rankerModel `
    --predictions $validationCandidates `
    --parseability-report (Join-Path $validationLabels 'evaluation.json') `
    --output (Join-Path $rankerRoot 'validation-reranked.jsonl')
```

```powershell
$modelArchive = Join-Path $env:TEMP 'InkCanvas-MathWriting-M6/math-reader-m6-634359fd.zip'
$modelDirectory = Join-Path $env:TEMP 'InkCanvas-MathWriting-M6/model'
$predictions = Join-Path $env:TEMP 'InkCanvas-MathWriting-Full/m6-validation-predictions.jsonl'
python tools/math-ink-eval/Benchmark-MathWritingOnnx.py `
    --dataset-root $datasetRoot `
    --manifest (Join-Path $manifestDir 'expressions-validation.jsonl') `
    --model-dir $modelDirectory `
    --model-archive $modelArchive `
    --output $predictions --beam 5 --threads 1
dotnet tools/math-ink-eval/bin/Release/net11.0/win-x64/MathInkEval.dll score-predictions `
    $datasetRoot $manifestDir $predictions tools/math-ink-eval/runs/m6-validation
```

The research reranker can be tuned on the fixed formula training manifest and rescored against the same validation predictions. Supplying several weights writes one prediction file per weight with the weight appended to the output name.

```powershell
python tools/math-ink-eval/Rerank-MathInkOnnx.py `
    --dataset-root $datasetRoot `
    --training-manifest (Join-Path $manifestDir 'expressions-train.jsonl') `
    --labels-cache (Join-Path $manifestDir 'normalized-training-labels.jsonl') `
    --predictions $predictions `
    --output (Join-Path $env:TEMP 'm6-reranked.jsonl') `
    --weights 0,0.02,0.08,0.16
```

Python packages `numpy`, `numba` and `onnxruntime` are required for ONNX evaluation. Training boosted-tree candidates additionally requires `scikit-learn`. The m6 weights are a third-party CC BY-NC-SA 4.0 artifact and are not part of the application build. A wider beam can improve candidate coverage while increasing CPU latency. The comparison archive is available in the author's m6 release, which reports the model card and weight license. [Professor Euler m6 release](https://github.com/dawei7/professor-euler-math-recognition/releases/tag/m6)

## CrispEmbed GGUF comparison

`Benchmark-MathWritingPosFormer.py` evaluates an installed CrispEmbed DLL and GGUF model directly from the same vector-stroke InkML manifest. It loads the model once, renders each formula from its X/Y traces, and records LaTeX token exact-match and inference latency. The DLL and model remain outside the application and are not part of the normal build.

```powershell
$researchRoot = 'D:/InkCanvasResearch/MathWriting'
$runtime = Join-Path $env:TEMP 'InkCanvas-MathWriting-PosFormer-20261201/runtime'
$manifest = Join-Path $researchRoot 'fulltrain-manifests-trainonly-v1/expressions-validation.jsonl'
$dataset = Join-Path $researchRoot 'sample-fulltrain-v1/mathwriting-2024'
python tools/math-ink-eval/Benchmark-MathWritingPosFormer.py `
    --dataset-root $dataset `
    --manifest $manifest `
    --library (Join-Path $runtime 'crispembed.dll') `
    --model (Join-Path $env:TEMP 'InkCanvas-MathWriting-PosFormer-20261201/posformer-mathwriting_v2-f32.gguf') `
    --output (Join-Path $env:TEMP 'posformer-validation.jsonl') `
    --threads 1 --polarity black-on-white
```

Use `--limit 10` for an input and runtime smoke run. Full validation omits that option and requires the fixed manifest SHA-256. CrispEmbed may write per-token decode diagnostics to stderr. The MathWriting-trained PosFormer GGUF scored 0.6% exact-match on the complete fixed validation in the prior ONNX comparison, so it is retained as negative architecture evidence.

`Benchmark-MathWritingOnnx.py` also supports `--strategy sampling` for batched top-k decoder sampling and `--strategy diverse-beam --diversity-penalty F` for token-diverse beam search. Both strategies write a `.run.json` sidecar with the fixed-manifest hash, prediction hash, decoder settings, and timing. Run `MathInkEval.dll score-predictions` on its JSONL output to measure exact match and candidate coverage. Optional n-gram reranking uses the normal manual `Rerank-MathInkOnnx.py` path.

## 迭代步骤

1. 固定数据归档、样本清单和基线报告，记录每个矢量样本与训练清单的哈希。
2. 用错误样本、笔画数分桶、空间结构统计和解析错误分类定位问题，只在 validation split 调整原型上限或置信度阈值。
3. 通过 `compare` 门槛后冻结候选，再手动运行官方 test split，并保存模型、验证对照和错误明细。

## 指标与审计

每轮输出保留训练模型元数据、训练清单哈希、模型大小、按样本的预测与候选、错误样本 JSONL、MathML 解析覆盖率、LaTeX token exact-match、字符错误率、按公式复杂度统计的结果和预热后的平均/p50/p95 识别耗时。候选比较按串行验证运行，避免并行负载互相影响性能门槛。

MathML exact match 只在 MathWriting 标签成功转换为 MathML 的样本上计为匹配，报告同时给出覆盖率。`latexTokenExactMatch` 在完整清单上比较预测与标签的 LaTeX token，作为 95% 识别目标。字符错误率使用可转成内部表达式的样本，并额外报告整套数据上带回退标签的结果。当前结构解析器不支持的标注会在覆盖率错误分类中单独统计。

短版本记录以 `dataset-audit.json`、`training.json`、`baseline.json`、`evaluation.json`、`validation-comparison.json` 和 `formula-errors.jsonl` 为准。比较入口要求 MathML exact-match、LaTeX token exact-match、字符错误率和预测覆盖率均不退步，平均和 p95 识别耗时均不超过基线的 1.25 倍，训练与验证产物合计低于 512 MiB。1.25 倍是本工具为低配设备设定的验证门槛，需在目标设备上复核。验证门槛未通过的模型不应进入默认识别路径。测试结果只在候选冻结后记录。

## 设备与体积限制

当前原型文件约 0.9 MB。额外清单、程序和评估记录远小于 0.5 GB。模型推理为 CPU 点云匹配，计时必须在目标 2017 Intel 白板设备上复测后才能确认课堂体验。运行记录会保留本机计时，不将开发机数据冒充为目标设备基准。

## 许可

MathWriting 数据集采用 CC BY-NC-SA 4.0。由该数据训练的原型模型保留数据来源、许可证和归档哈希。当前模型仅用于本地研究评估，没有放入应用资源或默认运行路径。将模型分发或用于产品前，需要按该许可证处理归属、非商业和相同方式共享要求。
