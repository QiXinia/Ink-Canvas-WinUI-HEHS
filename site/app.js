import './board.js';

const $ = selector => document.querySelector(selector);
const root = document.documentElement;
const theme = $('#theme');

function themeIcon() {
  const dark = root.dataset.theme === 'dark';
  theme.firstElementChild.textContent = dark ? '\uf8ba' : '\uf896';
  theme.title = dark ? '切换浅色外观' : '切换深色外观';
  theme.setAttribute('aria-label', theme.title);
  $('meta[name="theme-color"]').content = dark ? '#111923' : '#eff6fc';
  $('link[rel="icon"]').href = './assets/InkCanvas.' + (dark ? 'Dark' : 'Light') + '.svg';
}
themeIcon();
theme.onclick = () => {
  root.dataset.theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
  try { localStorage.setItem('ink-theme', root.dataset.theme); } catch {}
  themeIcon();
};

const movie = $('#movie');
const intro = movie.querySelector('video');
const clip = $('#demo');
const capture = $('#capture');
let autoResume = false;
$('#watch').onclick = () => {
  autoResume = !clip.paused;
  clip.pause();
  movie.showModal();
  intro.play().catch(() => {});
};
$('#close').onclick = () => movie.close();
movie.addEventListener('click', event => {
  if (event.target === movie) movie.close();
});
movie.addEventListener('close', () => {
  intro.pause();
  if (autoResume && visible) clip.play().catch(() => {});
});

const demonstrations = {
  windows: [
    ['\ue8ea','手写板书','从画坐标轴到标出关键等式，逐笔展开一道椭圆题的推导。','advanced-writing'],
    ['\uf3ad','PDF 批注','放大试卷，在题旁写下方程。翻回原页时，批注仍在原位。','gaokao-pdf'],
    ['\uf6a1','立体几何','旋转立方体，换一个角度观察平面与棱的交点。','geometry3d'],
    ['\uf840','课堂工具','设置小组讨论倒计时，随机抽取同学分享思路。','classroom']
  ],
  harmony: [
    ['\uf3ad','讲义批注','翻动讲义，用手写笔直接圈出需要讲解的内容。','harmony-pdf'],
    ['\ue6e5','自由书写','拖动悬浮工具栏，在书写区域旁展开或收起常用工具。','harmony-writing'],
    ['\ue582','化学与板书','绘制化学结构，再切换到绿色画板继续记录。','harmony-tools']
  ],
  android: [
    ['\ue8ea','平板白板','文件和翻页放在顶部，常用笔与橡皮留在手边。','tablet-lesson'],
    ['\uf3ad','双页阅读','在宽屏平板上并排打开两页，对照阅读并标注。','pdf-spread-tablet'],
    ['\uf6a1','函数绘图','输入方程，用侧面的工具调整参数和图像。','plot-tablet']
  ]
};

const feature = $('#features');
const platformTabs = document.querySelectorAll('.platforms button');
const choices = $('.choices');
const lessMotion = matchMedia('(prefers-reduced-motion: reduce)');
let visible = false;
let resumeClip = true;

function present(index, userAction) {
  const os = feature.dataset.os;
  const [,name,description,src] = demonstrations[os][index];
  [...choices.children].forEach((b, i) => b.setAttribute('aria-pressed', i === index));
  clip.pause();
  const screenshot = os === 'android';
  capture.hidden = !screenshot;
  clip.hidden = screenshot;
  if (screenshot) {
    clip.removeAttribute('src');
    clip.load();
    capture.src = './assets/' + src + '.png';
    capture.alt = name + '界面。' + description;
  } else {
    clip.poster = './assets/' + src + '.jpg';
    clip.src = './assets/' + src + '.mp4';
    clip.setAttribute('aria-label', name + '操作演示');
    resumeClip = userAction || !lessMotion.matches;
    if (resumeClip && visible && !movie.open) clip.play().catch(() => {});
  }
}
function switchPlatform(os, userAction) {
  feature.dataset.os = os;
  $('#window').dataset.os = os;
  platformTabs.forEach(b => b.setAttribute('aria-pressed', b.dataset.os === os));
  choices.replaceChildren();
  demonstrations[os].forEach(([icon,label,description], i) => {
    const button = document.createElement('button');
    button.className = 'choice';
    button.innerHTML = '<i aria-hidden="true"></i><span><strong></strong><p></p></span><i aria-hidden="true">&#xf2b1;</i>';
    button.firstChild.textContent = icon;
    button.querySelector('strong').textContent = label;
    button.querySelector('p').textContent = description;
    button.onclick = () => present(i, true);
    choices.append(button);
  });
  present(0, userAction);
}
platformTabs.forEach(b => b.onclick = () => switchPlatform(b.dataset.os, true));
switchPlatform('windows', false);
new IntersectionObserver(([entry]) => {
  visible = entry.isIntersecting;
  if (clip.hidden || movie.open) return;
  if (!visible) {
    if (clip.currentTime > 0) resumeClip = !clip.paused;
    clip.pause();
  } else if (resumeClip) clip.play().catch(() => {});
}, {threshold:0.25}).observe($('.showcase'));

const arch = $('#arch');
function installerLinks() {
  for (const format of ['msi','zip']) {
    const link = $('#' + format);
    link.href = link.href.replace(/win-(x64|arm64)\./, 'win-' + arch.value + '.');
    link.setAttribute('aria-label', '下载 Windows ' + arch.value + ' ' + link.textContent);
  }
}
arch.onchange = installerLinks;
installerLinks();

const nav = [...document.querySelectorAll('nav a[href^="#"]')];
function updateSection() {
  const atEnd = innerHeight + scrollY >= document.documentElement.scrollHeight - 2;
  let current = nav[0];
  for (const link of nav) {
    if (atEnd || $(link.hash).getBoundingClientRect().top <= 135) current = link;
    link.removeAttribute('aria-current');
  }
  current.setAttribute('aria-current','location');
}
addEventListener('scroll', updateSection, {passive:true});
updateSection();
