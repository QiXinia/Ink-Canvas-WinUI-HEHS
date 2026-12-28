import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { handwritingSample } from '../harmony/controls/src/main/ets/HandwritingSample.ts'
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts'
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts'
import { StrokeAttributes, TaperKind } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts'
import { SmartScriptMode, refineSmartScriptStrokes, smartScriptOptions } from '../harmony/core/src/main/ets/ink/SmartScriptEngine.ts'

const raw=JSON.parse(readFileSync(new URL('../shared/mobile/handwriting-preview.json',import.meta.url),'utf8')).strokes

function sample() {
  return handwritingSample().map(row=>{
    const style=new StrokeAttributes()
    style.BaseWidth=3
    style.TaperKind=TaperKind.None
    const ink=new InkStroke(style)
    const points=[]
    for(let i=0;i<row.length;i+=2)points.push(new InkPoint(row[i],row[i+1],0.5,3,i*4,0,0,false))
    ink.restorePoints(points)
    ink.complete()
    return ink
  })
}
function xy(inks) {
  return inks.map(ink=>ink.Points.flatMap(p=>[p.X,p.Y]))
}

test('Smart Script preview in Kotlin and ArkTS uses the same independent handwritten sample',()=>{
  const kt=readFileSync(new URL('../android/app/src/main/java/hehs/inkcanvas/qiqi/board/HandwritingSample.kt',import.meta.url),'utf8')
  const rows=[...kt.matchAll(/floatArrayOf\(([^)]+)\)/g)].map(m=>m[1].split(',').map(v=>Number(v.trim().replace(/f$/,''))))
  assert.deepEqual(rows,raw)
  assert.deepEqual(handwritingSample(),raw)
  const isolated=handwritingSample()
  isolated[0][0]=-20
  assert.deepEqual(handwritingSample(),raw)
})

test('The bilingual preview changes across all four modes without modifying its source ink',()=>{
  const original=sample()
  const rendered=[]
  for (const mode of [SmartScriptMode.Off,SmartScriptMode.Subtle,SmartScriptMode.Balanced,SmartScriptMode.Strong]) {
    const output=refineSmartScriptStrokes(original,smartScriptOptions(mode))??original
    const positions=xy(output)
    assert.deepEqual(positions.map(a=>a.length),raw.map(a=>a.length))
    assert(positions.flat().every(Number.isFinite))
    assert.deepEqual(xy(original),raw)
    if(mode===SmartScriptMode.Off)assert.deepEqual(positions,raw)
    for(const previous of rendered)assert.notDeepEqual(positions,previous)
    rendered.push(positions)
  }
})

test('Both spacing settings are visible on the two-line sample and can be reset',()=>{
  const original=sample()
  function draw(characters,lines) {
    return xy(refineSmartScriptStrokes(original,smartScriptOptions(SmartScriptMode.Balanced,characters,lines)))
  }
  const normal=draw(1,1)
  function span(strokes,axis) {
    const col=strokes.flat().filter((_,i)=>i%2===axis)
    return Math.max(...col)-Math.min(...col)
  }
  assert(span(draw(1.6,1),0)>span(draw(0.7,1),0)+5)
  assert(span(draw(1,1.6),1)>span(draw(1,0.8),1)+10)
  assert.deepEqual(draw(1,1),normal)
  assert.deepEqual(xy(original),raw)
})
