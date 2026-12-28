// Drawing primitives for local experiment files. Values and units are data.
// A drawing never loads a resource or supplies markup to the document.
(function(host,make){
  'use strict'
  if (typeof module==='object' && module.exports) module.exports=make()
  else host.InkPlots=make()
})(typeof window!=='undefined'?window:this,function(){
  'use strict'
  const clamp=(x,l,h)=>Math.min(h,Math.max(l,x))
  const half=Math.PI/2
  const colors={red:'#dc4239',green:'#188544',blue:'#1866cb',black:'#111318',white:'#ffffff',
    orange:'#f98023',yellow:'#facb35',magenta:'#b347a0',cyan:'#23b9cd',grey:'#8c97a7',gray:'#8c97a7',transparent:'#00000000'}
  function color(raw,ink){
    if (!raw) return null
    const key=raw.toLowerCase().replace(/^#/,'')
    if(Object.prototype.hasOwnProperty.call(colors,key)) return colors[key]
    if(!/^[0-9a-f]{6}([0-9a-f]{2})?$/.test(key)) return ink
    // Use the current theme's foreground for faint achromatic outlines.
    if(key.length===8 && /^([f]{6}|[0]{6})/.test(key) && parseInt(key.slice(6),16)<128)
      return ink+key.slice(6)
    return '#'+key
  }
  function transform(inputs,read){
    const t={rotate:0,translateX:0,translateY:0,scale:1,scaleX:1,scaleY:1,opacity:1}
    for(const input of inputs){
      const v=input.id===null?input.value:read(input.id)
      if (!Number.isFinite(v)) return null
      let f=(v-input.min)/(input.max-input.min)
      if(input.clamp) f=clamp(f,0,1)
      const mapped=input.mapMin+f*(input.mapMax-input.mapMin)
      if(!Number.isFinite(mapped))return null
      t[input.key]=mapped
    }
    return t
  }
  function resolve(layers,read){
    const out=[]
    for(const layer of layers){
      const transforms=layer.transforms.map(t=>({...t,values:transform(t.inputs,read)}))
      if(transforms.some(t=>!t.values)||layer.visible && !(read(layer.visible)>0))continue
      const values={...layer,transforms}
      for(const {id,key} of layer.inputs){
        const v=read(id)
        if(Number.isFinite(v))values[key]=v
      }
      out.push(values)
    }
    return out
  }
  function apply(g,{values:t,ox,oy}){
    g.globalAlpha*=clamp(t.opacity,0,1)
    g.translate(ox+clamp(t.translateX,-8,8),oy+clamp(t.translateY,-8,8))
    g.rotate(t.rotate%(2*Math.PI))
    g.scale(clamp(t.scale*t.scaleX,-32,32),clamp(t.scale*t.scaleY,-32,32))
    g.translate(-ox,-oy)
  }
  function geometry(g,a,ink){
    const begin=a.startAngle-half,end=begin+a.sweepAngle
    g.beginPath()
    switch(a.shape){
      case 'line':
        g.moveTo(a.startX,a.startY);g.lineTo(a.endX,a.endY);break
      case 'circle':g.arc(a.cx,a.cy,a.radius,0,Math.PI*2);break
      case 'arc':
        g.arc(a.cx,a.cy,a.radius,begin,end,a.sweepAngle<0)
        if(a.innerRadius>0)g.arc(a.cx,a.cy,a.innerRadius,end,begin,a.sweepAngle>0)
        else g.lineTo(a.cx,a.cy)
        g.closePath();break
      case 'rectangle':{
        const w=a.right-a.left,h=a.bottom-a.top
        if(g.roundRect && a.cornerRadius)g.roundRect(a.left,a.top,w,h,a.cornerRadius)
        else g.rect(a.left,a.top,w,h)
        break
      }
    }
    const fill=color(a.color,ink)
    if(a.shape!=='line' && fill){g.fillStyle=fill;g.fill()}
    const edge=color(a.lineColor,ink)||(a.shape==='line'?(fill||ink):null)
    if(edge && a.lineWidth>0){g.lineWidth=a.lineWidth;g.strokeStyle=edge;g.stroke()}
  }
  function tickStep(n){
    const size=10**Math.floor(Math.log10(n))
    return ([1,2,5,10].find(f=>size*f>=n)||10)*size
  }
  function scale(g,a,ink,side){
    const arc=a.shape==='circular',delta=a.max-a.min
    const x=a.endX-a.startX,y=a.endY-a.startY,len=Math.hypot(x,y)||1
    const start=a.startAngle-half
    const paint=color(a.color,ink)||ink
    g.fillStyle=g.strokeStyle=paint
    const text=(s,x,y,size,angle,maxWidth)=>{
      if(!s)return
      g.save();g.translate(x,y);g.rotate(angle)
      g.font='500 '+Math.max(10/side,.044*size)+'px "Segoe UI","HarmonyOS Sans",sans-serif'
      g.textAlign='center';g.textBaseline='middle';g.fillText(String(s),0,0,maxWidth)
      g.restore()
    }
    if(a.lineWidth>0 && delta){
      g.lineWidth=a.lineWidth
      g.beginPath()
      if(arc)g.arc(a.cx,a.cy,a.radius,start,start+a.sweepAngle,a.sweepAngle<0)
      else {g.moveTo(a.startX,a.startY);g.lineTo(a.endX,a.endY)}
      g.stroke()
    }
    // Bound the amount of paint per scale, including adversarial tick intervals.
    if(delta && (a.lineWidth || a.valueEvery)){
      const step=Math.max(a.step||tickStep(Math.abs(delta)/7),Math.abs(delta)/128)
      const parts=1+a.minor,minor=step/parts
      const count=Math.min(1024,Math.floor(Math.abs(delta)/minor+1e-7))
      const digits=a.precision??clamp(-Math.floor(Math.log10(step)),0,6)
      g.beginPath()
      for(let i=0;i<=count;i++){
        const f=i*minor/Math.abs(delta)
        if(arc&&Math.abs(a.sweepAngle)>=6.283 && f>=.999999)break
        const theta=start+a.sweepAngle*f
        const nx=arc?Math.cos(theta):y/len,ny=arc?Math.sin(theta):-x/len
        const px=arc?a.cx+nx*a.radius:a.startX+x*f,py=arc?a.cy+ny*a.radius:a.startY+y*f
        const length=i%parts===0?a.tic:a.minorTic
        if(length){g.moveTo(px,py);g.lineTo(px+nx*length,py+ny*length)}
        if(a.valueEvery && i%(parts*a.valueEvery)===0){
          const ang=a.orientation==='upright'?0:Math.atan2(ny,nx)+(a.orientation==='tangential'?half:0)
          text((a.min+f*delta).toFixed(digits),px+nx*a.valueDistance,py+ny*a.valueDistance,a.size,ang,.23)
        }
      }
      if(a.lineWidth>0){g.lineWidth=a.lineWidth;g.stroke()}
    }
    const label=a.label && a.unit?a.label+' ('+a.unit+')':a.label||a.unit
    text(label,a.labelX,a.labelY,a.size,0,.74)
  }
  function instrument(g,layers,x,y,w,h,ink){
    const side=Math.min(w,h)*.94
    if(side<8)return
    g.save()
    g.translate(x+(w-side)/2,y+(h-side)/2);g.scale(side,side)
    g.beginPath();g.rect(0,0,1,1);g.clip()
    for(const layer of layers){
      g.save()
      for(const t of layer.transforms)apply(g,t)
      if(layer.kind==='scale')scale(g,layer,ink,side)
      else geometry(g,layer,ink)
      g.restore()
    }
    g.restore()
  }
  function logSamples(view){
    if(!view.logX && !view.logY)return view
    // Every channel in a presentation shares the same x vector. Omit any
    // incomplete row and remember gaps so a line never bridges hidden data.
    const keep=[],blocks=[]
    let block=0,previous=-1
    for(let i=0;i<view.x.length;i++){
      if((view.logX && view.x[i]<=0)||(view.logY && !view.channels.every(c=>c.values[i]>0)))continue
      if(i!==previous+1)block++
      keep.push(i);blocks.push(block);previous=i
    }
    if(!keep.length)return null
    if(keep.length===view.x.length)return view
    return {...view,blocks,x:keep.map(i=>view.x[i]),
      channels:view.channels.map(c=>({...c,values:keep.map(i=>c.values[i])}))}
  }
  function project(view){
    return {x:view.logX?view.x.map(Math.log10):view.x,channels:view.logY?
      view.channels.map(c=>({...c,values:c.values.map(Math.log10)})):view.channels}
  }
  function logarithmicTicks(ticks){
    return ticks.map(({value})=>({value,label:String(Number((10**value).toPrecision(6)))}))
  }
  return {resolve,instrument,transform,logSamples,project,logarithmicTicks}
})
