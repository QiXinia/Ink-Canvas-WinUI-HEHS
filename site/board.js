const $ = selector => document.querySelector(selector);
const canvas = $('#board');
const ctx = canvas.getContext('2d');
const sample = document.createElement('canvas');
sample.width = 1800;
sample.height = 1006;
const chalk = sample.getContext('2d');
chalk.scale(2,2);
chalk.lineCap = chalk.lineJoin = 'round';
const paper = $('#window');
const white = '#f9f9eb', blue = '#89d9ff', gold = '#ffdb72', rose = '#ffa9a6';
const pages = [[],[],[]];
let page = 0;
let tool = 'pen';
let color = white;
let active = null;
const width = 900;
const height = 503;

function text(label,x,y,size,fill=white,family='KaiTi, STKaiti, "Kaiti SC", serif') {
  chalk.fillStyle = fill;
  chalk.font = size + 'px ' + family;
  chalk.fillText(label,x,y);
}
function math(label,x,y,size,fill=white) {
  chalk.fillStyle = fill;
  chalk.font = 'italic ' + size + 'px "Cambria Math", Georgia, serif';
  chalk.fillText(label,x,y);
}
function path(d,color=white,size=3) {
  chalk.strokeStyle = color;
  chalk.lineWidth = size;
  chalk.stroke(new Path2D(d));
}
function triangle() {
  chalk.save();
  chalk.translate(83,122);
  chalk.rotate(-.035);
  text('勾股定理',0,0,54);
  path('M 3 20 Q 118 10 214 18 M 92 26 Q 156 17 199 22',gold,3);
  math('a²',0,105,59,blue);
  math('+',67,103,47);
  math('b²',119,105,59,white);
  math('=',184,103,47);
  math('c²',240,105,59,gold);
  math('3²  +  4²  =  5²',12,183,40);
  path('M 288 182 l 10 10 Q 314 162 337 151',rose,5);
  chalk.restore();
  const triangle = new Path2D('M 492 72 L 492 324 L 828 324 Z');
  chalk.fillStyle = '#a0d6ef0e';
  chalk.fill(triangle);
  path('M492 72 Q490 209 492 324',blue,5);
  path('M492 324 Q657 321 828 324',white,5);
  path('M493 72 Q655 196 828 324',gold,5);
  path('M493 294 L522 294 L522 323',white,3);
  math('a',441,208,49,blue);
  math('b',642,370,46);
  math('c',680,167,51,gold);
  path('M730 132 q14 -18 18 -36 M746 149 q31 -11 48 -13 M709 122 l-4 -20',gold,3.6);
  chalk.setLineDash([7,9]);
  path('M354 167 Q397 108 452 124',white,2);
  chalk.setLineDash([]);
  path('M434 113 L453 124 L434 134',white,2.5);
}

function sine() {
  text('三角函数的图像',70,81,42);
  math('y = sin x',503,80,33,blue);
  math('y = cos x',689,80,33,gold);
  path('M64 254H846 M834 245L846 254L834 263 M105 389V115 M96 127L105 115L114 127',white,2.6);
  for (let i=0;i<=4;i++) {
    const x=105+i*174;
    path('M'+x+' 248v12',white,2);
    math(['0','π/2','π','3π/2','2π'][i],x-16,291,24);
  }
  for (const [f,col] of [[Math.sin,blue],[Math.cos,gold]]) {
    chalk.beginPath();
    chalk.lineWidth=4;
    chalk.strokeStyle=col;
    for (let dx=0;dx<=696;dx++) chalk.lineTo(105+dx,254-107*f(dx*Math.PI/348));
    chalk.stroke();
  }
}
function preparePage() {
  chalk.clearRect(0,0,width,height);
  if (page===0) triangle();
  if (page===1) sine();
  $('#prev').disabled = page===0;
  $('#next').disabled = page===pages.length-1;
  $('#page').textContent = (page+1) + ' / ' + pages.length;
  render();
}
function stroke(entry) {
  if (entry.kind === 'clear') {
    ctx.clearRect(0,0,width,height);
    return;
  }
  ctx.save();
  ctx.lineCap = ctx.lineJoin = 'round';
  if (entry.kind === 'eraser') ctx.globalCompositeOperation = 'destination-out';
  if (entry.kind === 'marker') ctx.globalAlpha = .45;
  ctx.lineWidth = entry.kind === 'pen' ? 4.2 : entry.kind === 'marker' ? 27 : 41;
  ctx.strokeStyle = entry.color;
  ctx.beginPath();
  const pts = entry.points;
  ctx.moveTo(pts[0].x,pts[0].y);
  for (let i=1;i<pts.length-1;i++) {
    const a=pts[i], b=pts[i+1];
    ctx.quadraticCurveTo(a.x,a.y,(a.x+b.x)/2,(a.y+b.y)/2);
  }
  const end = pts[pts.length-1];
  ctx.lineTo(end.x+.01,end.y+.01);
  ctx.stroke();
  ctx.restore();
}
function render() {
  ctx.setTransform(canvas.width/width,0,0,canvas.height/height,0,0);
  ctx.clearRect(0,0,width,height);
  ctx.drawImage(sample,0,0,width,height);
  for (const step of pages[page]) stroke(step);
  if (active) stroke(active);
  $('#undo').disabled = !pages[page].length;
}
let frame;
function redraw() {
  if (frame) return;
  frame=requestAnimationFrame(() => { frame=0;render(); });
}
new ResizeObserver(() => {
  const scale = Math.min(3,devicePixelRatio || 1);
  canvas.width = Math.round(canvas.clientWidth*scale);
  canvas.height = Math.round(canvas.clientHeight*scale);
  redraw();
}).observe(canvas);

function point(event) {
  const rect=canvas.getBoundingClientRect();
  return { x:(event.clientX-rect.left)*width/rect.width, y:(event.clientY-rect.top)*height/rect.height };
}
function finish() {
  if (!active) return;
  pages[page].push(active);
  active=null;
  redraw();
}
canvas.onpointerdown = event => {
  if (active || event.button!==0) return;
  canvas.setPointerCapture(event.pointerId);
  active={id:event.pointerId,kind:tool,color,points:[point(event)]};
  redraw();
};
canvas.onpointermove = event => {
  if (event.pointerId!==active?.id) return;
  const batch=event.getCoalescedEvents?.();
  for (const e of batch?.length ? batch : [event]) active.points.push(point(e));
  redraw();
};
canvas.onpointerup = event => {
  if (event.pointerId!==active?.id) return;
  active.points.push(point(event));
  finish();
};
canvas.onlostpointercapture = event => {
  if (event.pointerId===active?.id) finish();
};
canvas.onpointercancel = event => {
  if (event.pointerId===active?.id) {active=null;redraw();}
};

function selectTool(name) {
  tool=name;
  for (const button of document.querySelectorAll('[data-tool]')) {
    button.setAttribute('aria-pressed', button.dataset.tool===tool);
  }
}
function selectColor(value) {
  color=value;
  for (const button of document.querySelectorAll('[data-color]')) {
    button.setAttribute('aria-pressed', button.dataset.color===color);
  }
}
for (const button of document.querySelectorAll('[data-tool]')) {
  button.setAttribute('aria-label',button.textContent.slice(1));
  button.onclick=() => {
    selectTool(button.dataset.tool);
    if (tool==='marker' && color===white) selectColor('#ffd362');
  };
}
for (const button of document.querySelectorAll('[data-color]')) {
  button.onclick=() => {
    if (tool==='eraser') selectTool('pen');
    selectColor(button.dataset.color);
  };
}
function flip(step) {
  finish();
  page=Math.min(pages.length-1,Math.max(0,page+step));
  preparePage();
}
$('#prev').onclick=()=>flip(-1);
$('#next').onclick=()=>flip(1);
$('#clear').onclick=() => {finish();pages[page].push({kind:'clear'});redraw();};
$('#undo').onclick=() => {finish();pages[page].pop();redraw();};
$('#restore').onclick=() => {active=null;pages[page]=[];selectTool('pen');selectColor(white);redraw();};
canvas.onkeydown=event=>{
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase()==='z') {
    event.preventDefault();
    $('#undo').click();
  }
  if (event.key==='ArrowRight') flip(1);
  if (event.key==='ArrowLeft') flip(-1);
};
const zoom=$('#expand');
function expand(value) {
  paper.classList.toggle('expanded',value);
  document.body.classList.toggle('expanded',value);
  for (const el of document.querySelectorAll('header,footer,.pitch,#features,#download')) el.inert=value;
  zoom.firstChild.textContent=value?'\uf166':'\ue692';
  zoom.title=value?'还原窗口':'放大白板';
  zoom.setAttribute('aria-label',zoom.title);
  zoom.focus({preventScroll:true});
}
zoom.onclick=()=>expand(!paper.classList.contains('expanded'));
document.addEventListener('keydown',event=>{
  if (event.key==='Escape' && paper.classList.contains('expanded')) expand(false);
});
preparePage();
