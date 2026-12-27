# Ink Canvas 官网

[Cloudflare Pages](https://inkcanvas-hehs.pages.dev/) · [GitHub Pages](https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/site/)

本分支的 `site/` 包含官网的 HTML、CSS、脚本、字体与演示素材，无需编译。所有站内资源都使用相对路径，两个站点可以共用文件。根目录的 `index.html` 承载[鸿蒙版用户协议](https://qixinia.github.io/Ink-Canvas-WinUI-HEHS/)，请保留该地址。

## 本地预览

在 `gh-pages` 分支根目录运行 `python -m http.server 8080 --bind 127.0.0.1`，浏览器访问 `http://127.0.0.1:8080/site/`。检查试写、撤销、翻页、视频播放和三端演示。更新下载区时，核对两个 Windows 架构、两个 APK 和 HAP 的版本与附件名。

## 发布

1. 将审核后的改动推送至 `gh-pages`。GitHub Pages 从此分支根目录发布。等构建完成后访问 `/site/` 核对新版。
2. Cloudflare Pages 使用[直接上传](https://developers.cloudflare.com/pages/get-started/direct-upload/)。首次使用 Wrangler 时，通过 `npm.cmd exec --yes --package=wrangler@4.177.0 -- wrangler login` 登录有权限的 Cloudflare 账户。
3. 在已同步的 `gh-pages` 工作目录中运行以下 PowerShell 命令，将同一个提交的 `site/` 发布到生产环境。

```powershell
git fetch origin gh-pages
if ($LASTEXITCODE -ne 0) { throw '同步失败' }
$commit = git rev-parse HEAD
if ((git branch --show-current) -ne 'gh-pages' -or $commit -ne (git rev-parse FETCH_HEAD)) { throw '请先同步 gh-pages 分支' }
if (git status --porcelain --untracked-files=all -- site) { throw 'site 下有未提交的变更' }
npm.cmd exec --yes --package=wrangler@4.177.0 -- wrangler pages deploy ./site --project-name inkcanvas-hehs --branch gh-pages --commit-hash $commit --no-bundle
```

发布后在两个地址分别检查首页和下载入口。Cloudflare 的生产部署提交应与 `git rev-parse HEAD` 相同。
