import { test } from 'node:test'
import assert from 'node:assert/strict'
import A from '../harmony/entry/src/main/resources/rawfile/physics/analysis.js'
const {compile, expression, meter} = A
const run = (name,params,inSlots=params.map(()=>''),outSlots=[''],options={}) =>
  compile(name,inSlots,outSlots,options)(params)
const near = (actual,expected,tolerance=1e-9) => {
  assert.equal(actual.length,expected.length)
  actual.forEach((v,i)=>assert.ok(Math.abs(v-expected[i])<=tolerance, i+' got '+v+' instead of '+expected[i]))
}

test('formula parser handles scalar and vector slots, signed numbers, precedence and scientific notation',()=>{
  assert.deepEqual(expression('sqrt([1_]^2+[2_]^2) + [3]',3)([[3,6,7],[4,8],[-10,1]]),[6,11])
  assert.deepEqual(expression('2^3^2 - 2^-2 + -2^2 + round(-2.5) + 2e+1%3',0)([]),[506.75])
  near(expression('atan2(1,0)+min(4,abs(-2))-max(.2,1e-3)',0)([]),[Math.PI/2+1.8])
  assert.deepEqual(expression('[1] * 2',1)([[]]),[])
  assert.deepEqual(run('formula',[[1,2,3]],['in'],['out'],{formula:'[1_]^2'}),[[1,4,9]])
})

test('formula rejects executable constructs, malformed slots, excessive nesting and work',()=>{
  for(const text of ['','sin()','cos(1,2)','1e','4/','2(3)','[0]','[2]','[1][1]','[[1]]','1e500',
    'constructor(2)','window.value','atan2(7)','(2','2)','Math.sin(1)','[1] = 5','min(1,2,3)','()=>0',
    '1'.repeat(2000),'('.repeat(80)+'1'+')'.repeat(80)]) assert.throws(()=>expression(text,1),text)
  assert.throws(()=>expression('[1_]^2+1',1)([Array(51).fill(1)],meter(100)),/budget/)
  assert.throws(()=>compile('constructor',[],['']),/unsupported/)
  assert.throws(()=>compile('if',['a','a'],['result']))
})

test('arithmetic expands last values, respects labelled slots and accepts an empty input',()=>{
  assert.deepEqual(run('divide',[[2],[6,4,5]],['divisor','dividend']),[[3,2,2.5]])
  assert.deepEqual(run('multiply',[[1,2],[3,4,5],[2]]),[[6,16,20]])
  assert.deepEqual(run('subtract',[[5,8],[1],[2]]),[[2,5]])
  assert.deepEqual(run('add',[[1],[]]),[[]])
  assert.deepEqual(run('power',[[2],[1,2,3]]),[[2,4,8]])
  assert.deepEqual(run('gcd',[[6,12],[9,18]]),[[3,6]])
  assert.deepEqual(run('lcm',[[6,12],[9,18]]),[[18,36]])
  assert.deepEqual(run('round',[[-1.5,1.5]]),[[-2,2]])
  near(run('sin',[[0,90,-90]],['value'],['sin'],{deg:true})[0],[0,1,-1])
  near(run('atan2',[[0,1],[1,1]],['x','y'],['atan2'],{deg:true})[0],[90,45])
})

test('statistics skip missing values, return sample deviation and retain empty bins',()=>{
  assert.deepEqual(run('average',[[1,NaN,2,3]],['buffer'],['stddev','average']),[[1],[2]])
  assert.deepEqual(run('binning',[[-1.5,-1,.5,2,2],[-1],[1]],['in','x0','dx'],['binStarts','binCounts']),
    [[-2,-1,0,1,2],[1,1,1,0,2]])
  assert.deepEqual(run('movingaverage',[[1,2,NaN,1,2],[2]],['data','width'],['data'],{dropIncomplete:true}),[[1.5,1.5,1.5]])
  assert.throws(()=>run('binning',[[1,1e12]],['in'],['binStarts','binCounts']),/budget/)
  near(run('gausssmooth',[[4,4,4,4]])[0],[4,4,4,4])
})

test('peak detection and crossings refer to true x positions and handle repeated runs',()=>{
  const args=[[0,.1,.4,.7,1],[2,3,-1,4,1],[1]]
  assert.deepEqual(run('max',args,['x','y','threshold'],['max','position'],{multiple:true}),[[3,4],[.1,.7]])
  assert.deepEqual(run('min',args,['x','y','threshold'],['min','position']),[[-1],[.4]])
  assert.deepEqual(run('threshold',args,['x','y','threshold'],['position']),[[.7]])
  assert.deepEqual(run('threshold',args,['x','y','threshold'],['position'],{falling:true}),[[.4]])
  assert.ok(Number.isNaN(run('threshold',[[2,2,2]])[0][0]))
})

for(const n of [1,4,7,10,63,256]){
  test('complex Fourier round trip at '+n+' values',()=>{
    const a=Array.from({length:n},(_,i)=>Math.cos(i*.17)+.25),b=a.map((x,i)=>x*Math.sin(i*.27))
    for(const norm of ['backward','forward','ortho','none']){
      const fn=name=>compile(name,['re','im'],['re','im'],{normalization:norm})
      const spectrum=fn('fft')([a,b]),[x,y]=fn('idft')(spectrum)
      const scale=norm==='none'?n:1
      near(x,a.map(v=>v*scale),1e-8);near(y,b.map(v=>v*scale),1e-8)
      if(norm==='backward')near([spectrum[0][0]],[a.reduce((s,v)=>s+v,0)])
    }
  })
}

test('correlations, smoothing, integration and interpolation preserve measurement semantics',()=>{
  const [lags,ac]=run('autocorrelation',[[10,11,12],[1,2,4]],['x','y'],['x','y'])
  near(lags,[0,1,2]);near(ac,[7,5,4])
  near(run('crosscorrelation',[[1,2,3,4],[1,2]])[0],[5,8])
  near(run('butterworth',[[1,1,1],[-1,0,1],[1],[1]],['y','x','n','cutoff'],['filtered'])[0],
    [Math.SQRT1_2,1,Math.SQRT1_2])
  assert.deepEqual(run('differentiate',[[1,3,2]]),[[2,-1]])
  assert.deepEqual(run('integrate',[[1,3,2]]),[[1,4,6]])
  assert.deepEqual(run('interpolate',[[0,2,5],[1,3,9],[-2,1,4,7]]),[[1,2,7,9]])
})

test('grouped filters, sorting, splitting and reductions keep corresponding sample indices',()=>{
  assert.deepEqual(run('rangefilter',[[0,1,2],[1],[4,5,6]],['in','min','in'],['','']),[[1,2],[5,6]])
  assert.deepEqual(run('sort',[[3,2,4],[11,12,13]],['',''],['','']),[[2,3,4],[12,11,13]])
  assert.deepEqual(run('match',[[1,NaN,3],[11,12,13]],['',''],['','']),[[1,3],[11,13]])
  assert.deepEqual(run('subrange',[[9,8,7,6],[1],[2]],['in','from','length']),[[8,7]])
  assert.deepEqual(run('split',[[1,2,3,4],[2],[1]],['data','index','overlap'],['out1','out2']),[[1,2],[2,3,4]])
  assert.deepEqual(run('reduce',[[2],[0,1,2,3],[1,2,3,4]],['factor','x','y'],['x','y'],{averageX:true,sumY:true}),[[.5,2.5],[3,7]])
  assert.throws(()=>run('reduce',[[1e-9],[1,2]],['factor','x'],['x']),/budget/)
})

test('an unreturned channel still filters rows without creating an extra output',()=>{
  assert.deepEqual(run('match',[[11,12,13],[1,NaN,3]]),[[11,13]])
  assert.deepEqual(run('rangefilter',[[11,12,13,14],[-1,1,10,2],[0],[2]],['in','in','min','max']),[[12,14]])
  assert.throws(()=>compile('match',['in'],['out','out']))
  assert.throws(()=>compile('rangefilter',['in','min'],['out','out']))
})

test('generators are limited and conditions distinguish no update from explicit clear',()=>{
  assert.deepEqual(compile('const',[],['out'])([],meter(),3),[[0,0,0]])
  assert.deepEqual(run('ramp',[[1],[3],[5]]),[[1,1.5,2,2.5,3]])
  assert.deepEqual(run('append',[[1,2],[3,4]]),[[1,2,3,4]])
  assert.deepEqual(run('count',[[1,3]]),[[2]])
  assert.deepEqual(run('first',[[1,3]]),[[1]])
  assert.deepEqual(run('if',[[1],[2],[]],['a','b','true'],['result'],{less:true}),[[]])
  assert.deepEqual(run('if',[[1],[2],[]],['a','b','true'],['result'],{greater:true}),[undefined])
  assert.throws(()=>run('const',[[1e9]],['length']),/budget/)
  assert.throws(()=>compile('ramp',['start'],['out']))
})
