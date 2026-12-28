import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts'
import { decodeLabChartMetadata, encodeLabChartMetadata, validLabFrame } from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts'
import Signals from '../harmony/entry/src/main/resources/rawfile/physics/signals.js'

const fixtures = JSON.parse(readFileSync(new URL('../shared/physics/chart-fixtures.json',import.meta.url))).cases
for (const entry of fixtures) {
  test('portable physics image metadata · ' + entry.id, () => {
    const decoded = decodeLabChartMetadata(entry.metadata)
    if (!entry.samples) return assert.equal(decoded, null)
    assert.ok(decoded)
    assert.ok(validLabFrame(decoded.frame))
    assert.equal((decoded.dataset ?? decoded.frame).x.length, entry.samples)
    assert.deepEqual(decodeLabChartMetadata(encodeLabChartMetadata(decoded.frame, decoded.dataset)), decoded)
  })
}

test('board images preserve a full local dataset across save, reload and resave', () => {
  const data = {title:'选区 · 测量',xName:'时间',xUnit:'s',
    x:Array.from({length:801},(_,i)=>i/80),
    channels:[{name:'Δy',unit:'cm',values:Array.from({length:801},(_,i)=>Math.sin(i/20))}]}
  const wire = Signals.frame(data,1), local = Signals.dataset(data,1)
  assert.equal(wire.x.length <= 256,true)
  assert.equal(wire.dataset,undefined)
  assert.equal(validLabFrame(local),false)
  const metadata = encodeLabChartMetadata(wire,local)
  const doc = new BoardDocument()
  doc.Current.Images.push({
    Id:'lab-test',ContentType:'image/png',Name:'chart.png',Data:'aW1hZ2U=',Metadata:metadata,
    Width:300,Height:180,Opacity:1,Left:7,Top:11,LayerOrder:3,Transform:[1,0,0,1,0,0]
  })
  const saved = doc.saveBoardJson()
  const reopened = new BoardDocument()
  reopened.loadJson(saved)
  const img = reopened.Current.Images[0]
  assert.equal(img.Metadata, metadata)
  assert.deepEqual(decodeLabChartMetadata(img.Metadata), {frame:wire,dataset:local})
  assert.equal(JSON.parse(reopened.saveBoardJson()).Pages[0].Images[0].Metadata, metadata)
})
