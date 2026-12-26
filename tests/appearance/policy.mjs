import {strict as assert} from 'node:assert'
import {choose,defaults,contrast,accent,validateController,matchesView} from '../../framework/frontend/src/appearance/resolve.ts'
import {readFileSync} from 'node:fs'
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
