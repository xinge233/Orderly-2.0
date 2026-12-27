import {strict as assert} from 'node:assert'
import {choose,defaults,contrast,accent,validateController,matchesView,declaredViews,canReleaseModel,releaseAll} from '../../framework/frontend/src/appearance/resolve.ts'
import {readFileSync,existsSync} from 'node:fs'
const themes=[{id:'m-default',target:'m',api:1,base:'default'},
  {id:'m-alt',target:'m',api:1,base:'alternate',match:'night'}]
const p=defaults()
const pick=(list=themes)=>choose(p,'m',list).theme.id
assert.equal(pick(),'m-default')
p.global='night'
assert.equal(pick(),'m-alt')
const more=[...themes,{...themes[1],id:'m-custom'}]
assert.equal(pick(more),'m-default')
p.last['night/m']='m-custom'
assert.equal(pick(more),'m-custom')
p.choices['night/m']='m-default'
assert.equal(pick(),'m-default')
p.locks.m='m-alt'
assert.equal(pick(),'m-alt')
assert.equal(pick([themes[0]]),'m-default')
assert.equal(p.locks.m,'m-alt')
delete p.locks.m
p.remember=false
assert.equal(pick(),'m-alt')
p.auto=false
assert.equal(pick(),'m-default')
p.auto=true
assert.equal(pick([...themes.slice(0,1),{...themes[1],api:2}]),'m-default')
assert.equal(pick([...themes.slice(0,1),{...themes[1],target:'other'}]),'m-default')
for(const dark of [true,false]){
  const bg=dark?'#202b42':'#f1f5f5'
  for(const color of ['#eee','#eeeeee','#111111','blue','#123456',undefined])
    assert.ok(contrast(accent(color,dark,false),bg)>=4.5)
}

// P5.3: legacy two-view manifests still normalize, new manifests accept any number of unique variants.
const legacy={id:'m',version:'2',viewApi:1,tools:[1,1],operations:['list'],summary:'s',action:'a',defaultTitle:'旧默认',alternateTitle:'旧备用',adaptTo:'night'}
assert.deepEqual(declaredViews(legacy).map(v=>[v.variant,v.title,v.match]),[['default','旧默认',undefined],['alternate','旧备用','night']])
assert.deepEqual(declaredViews({...legacy,alternateTitle:undefined}).map(v=>v.variant),['default'])
const many=declaredViews({...legacy,views:[
  {variant:'default',title:'列表'},
  {variant:'month',title:'月历'},
  {variant:'board',title:'看板',match:'night',accent:'#AABBCC',radius:12},
  {variant:'compact',title:'紧凑',match:'bad theme!',accent:'red',radius:99}
]})
assert.deepEqual(many.map(v=>v.variant),['default','month','board','compact'])
assert.equal(many[2].match,'night'); assert.equal(many[2].radius,12); assert.equal(many[2].accent,'#AABBCC')
assert.equal(many[3].match,undefined); assert.equal(many[3].accent,undefined); assert.equal(many[3].radius,undefined)
assert.throws(()=>declaredViews({...legacy,views:[{variant:'default'},{variant:'month'},{variant:'month'}]}))
assert.throws(()=>declaredViews({...legacy,views:[{variant:'default'},{variant:'Bad Id'}]}))
assert.throws(()=>declaredViews({...legacy,views:[{variant:'month',title:'月历'}]}))
assert.throws(()=>declaredViews({...legacy,views:'month'}))
assert.throws(()=>validateController({...JSON.parse(readFileSync('modules/calendar/actions.json','utf8')),toolApi:1},{...legacy,id:'schedule',operations:['list','edit','delete','create'],views:[{variant:'month'}]}))
validateController({...JSON.parse(readFileSync('modules/calendar/actions.json','utf8')),toolApi:1},{...legacy,id:'schedule',operations:['list','edit','delete','create'],views:many})

// Arbitrary variants participate in lock/memory, but never auto-match unless declared.
const custom=[{id:'m-default',target:'m',api:1,base:'default',title:'列表'},
  {id:'m-month',target:'m',api:1,base:'month',title:'月历'},
  {id:'m-board',target:'m',api:1,base:'board',title:'看板',match:'night'},
  {id:'m-alt',target:'m',api:1,base:'alternate',title:'旧备用',match:'night'},
  {id:'legacy-default',target:'legacy',api:1,base:'default',title:'旧默认'}]
let c=defaults()
assert.equal(choose(c,'m',custom).theme.id,'m-default')
c.global='night'
assert.equal(choose(c,'m',custom).theme.id,'m-default')
assert.equal(choose(c,'m',custom).reason,'多个适配，请选择')
c.last['night/m']='m-board'; assert.equal(choose(c,'m',custom).theme.id,'m-board')
c.choices['night/m']='m-month'; c.locks.m='m-month'
assert.equal(choose(c,'m',custom).theme.id,'m-month')
c.global='harbor'; assert.equal(choose(c,'m',custom).theme.id,'m-month')
c.locks.m='m-gone'; assert.equal(choose(c,'m',custom).theme.id,'m-default'); assert.equal(c.locks.m,'m-gone')
let d=defaults(); d.global='harbor'; d.choices['harbor/m']='m-month'; d.remember=true
assert.equal(choose(d,'m',custom).theme.id,'m-month')
d.remember=false; assert.equal(choose(d,'m',custom).theme.id,'m-default')
assert.equal(choose(defaults(),'legacy',custom).theme.id,'legacy-default')
assert.equal(choose({...defaults(),global:'night',choices:{'night/m':'m-future'}},'m',custom).theme.id,'m-default')
assert.equal(choose(defaults(),'m',[...custom,{id:'m-unknown',target:'m',api:1,base:'not valid'}]).theme.id,'m-default')

// Release guards are conservative: only explicit idle built-in shapes or controller guards pass.
const scheduleIdle={editing:false,busy:false,edit(){},load(){},form:{}}
const scheduleBusy={...scheduleIdle,editing:true}
const ref=(value)=>({__v_isRef:true,value})
const explorerIdle={command:'',busy:false,prepare(){},apply(){},rows:[]}
assert.equal(canReleaseModel(scheduleIdle),true)
assert.equal(canReleaseModel({...scheduleIdle,editing:ref(false),busy:ref(false)}),true)
assert.equal(canReleaseModel(scheduleBusy),false)
assert.equal(canReleaseModel({...scheduleIdle,busy:true}),false)
assert.equal(canReleaseModel({...scheduleIdle,form:undefined}),true)
assert.equal(canReleaseModel({editing:false,busy:false,edit(){},load(){}}),false)
assert.equal(canReleaseModel(explorerIdle),true)
assert.equal(canReleaseModel({...explorerIdle,command:'rename'}),false)
assert.equal(canReleaseModel({...explorerIdle,busy:true}),false)
assert.equal(canReleaseModel({...explorerIdle,prepare:undefined}),false)
for(const unknown of [null,undefined,'',false,0,{},[],{editing:false},{command:''}])assert.equal(canReleaseModel(unknown),false)
assert.equal(releaseAll([]),true)
assert.equal(releaseAll([()=>true,()=>true]),true)
assert.equal(releaseAll([()=>true,()=>false]),false)
assert.equal(releaseAll([()=>true,()=>1]),false)
assert.equal(releaseAll([()=>true,()=>{throw Error('no')}]),false)
assert.equal(releaseAll([null]),false)
assert.equal(releaseAll((function*(){yield ()=>true;throw Error('broken')})()),false)
assert.ok(readFileSync('framework/frontend/src/appearance/manager.ts','utf8').includes('export function canReleaseViews():boolean'))
assert.ok(readFileSync('framework/frontend/src/appearance/ViewHost.vue','utf8').includes('trackView('))
assert.ok(readFileSync('framework/backend/appearance/ThemeStore.cs','utf8').includes('[a-z][a-z0-9-]{0,31}'))
console.log('PASS dynamic view catalog, legacy normalization, arbitrary-variant selection, conservative release guards')

const {discoverViews}=await import('../../scripts/build/Views.mjs')
const discoveredAll=discoverViews()
for(const source of ['calendar','files']){
  const id=JSON.parse(readFileSync('modules/'+source+'/actions.json','utf8')).id
  const declared=JSON.parse(readFileSync('modules/'+source+'/themes/views.json','utf8')).views
  for(const view of declared)assert.ok(existsSync('modules/'+source+'/'+view.entry),view.entry)
  const discovered=discoveredAll.filter(v=>v.source===id)
  assert.deepEqual(discovered.map(v=>v.variant),declared.map(v=>v.variant))
}
assert.deepEqual(discoveredAll.filter(v=>v.source==='schedule').map(v=>v.variant),['default','alternate','month'])
assert.equal(JSON.parse(readFileSync('modules/calendar/themes/views.json','utf8')).views.find(v=>v.variant==='month').match,undefined)
console.log('PASS module view manifests discovered without hardcoded ids; calendar has default/alternate/month')
console.log('PASS lock, explicit default, matching, ambiguity, last selection, disable memory, compatibility, contrast')
for(const source of ['calendar','files']){
  const feature=JSON.parse(readFileSync('modules/'+source+'/actions.json','utf8'))
  const id=feature.id
  for(const ui of [1,2])for(const service of [1,2]){
    const m={id,viewApi:1,tools:[1,ui],operations:['list']}
    const f={...feature,toolApi:service}
    if(service>ui)assert.throws(()=>validateController(f,m))
    else validateController(f,m)
    assert.throws(()=>validateController({...f,actions:[]},m))
    assert.throws(()=>validateController(f,{...m,id:'wrong'}))
    assert.equal(matchesView(id,'default',ui,{source:id,variant:'default',viewApi:service}),ui===service)
    console.log('PASS '+id+' contract fixture UI '+ui+' / tool API '+service+' '+(service>ui?'blocked':'accepted'))
  }
}
