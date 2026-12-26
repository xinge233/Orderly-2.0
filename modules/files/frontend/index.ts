import { createApp, h, onMounted, ref } from 'vue'
import type { ResourceContext } from '../../../framework/contracts/public/resource'
import type { Entry, ExplorerBindings } from '../contracts/explorer'
import View from '../themes/default/Explorer.vue'

function bindings(context:ResourceContext):ExplorerBindings {
  const path=ref(''), mode=ref('list'), query=ref(''), ext=ref(''), min=ref<number>(), max=ref<number>()
  const rows=ref<Entry[]>([]), selected=ref<string[]>([]), skipped=ref(0), target=ref(''), overwrite=ref(false)
  const busy=ref(false), error=ref(''), info=ref(''), command=ref('')
  const labels:Record<string,string>={mkdir:'新建目录',rename:'重命名',move:'移动',copy:'复制',recycle:'移入回收区'}
  const relative=(name:string)=>path.value?path.value+'\\'+name:name
  function prepare(action:string){
    command.value=action;target.value='';overwrite.value=false;info.value=''
  }
  async function run(op='',args:Record<string,unknown>={}){
    if(busy.value||!context.root) return
    busy.value=true;error.value='';info.value=''
    try{
      if(op==='info'){
        const item=await context.call<{hash:string}>('info',args)
        info.value=args.path+' · SHA-256 '+item.hash
        return
      }
      if(op) await context.call(op,args)
      selected.value=[];prepare('')
      rows.value=[]
      const reply=await context.call<{rows:Entry[];skipped:number}>(mode.value,mode.value==='search'?
        {path:path.value,query:query.value,extension:ext.value,minBytes:min.value||0,maxBytes:max.value==null||String(max.value)===''?undefined:max.value}:{path:path.value})
      skipped.value=reply.skipped;rows.value=reply.rows
    }catch(e){error.value=(e as Error).message}
    finally{busy.value=false}
  }
  function browse(folder:string,view='list'){
    path.value=folder;mode.value=view;void run()
  }
  function apply(){
    const op=command.value
    const first=selected.value[0]
    if(op==='mkdir') return run(op,{path:relative(target.value)})
    if(op==='rename') return run(op,{path:first,name:target.value})
    if(selected.value.length>1) return run('batch',{paths:selected.value,action:op,directory:target.value,overwrite:overwrite.value})
    if(op==='recycle') return run(op,{path:first})
    return run(op,{path:first,target:target.value,overwrite:overwrite.value})
  }
  onMounted(()=>run())
  const {root,chooseRoot}=context
  return { path, mode, query, ext, min, max, rows, selected, skipped, target, overwrite, busy, error, info, command, labels, prepare, run, browse, apply, root, chooseRoot }
}

export function mount(element:HTMLElement, context:ResourceContext){
  const app=createApp({
    setup(){
      const model=bindings(context)
      return ()=>h(View,{model})
    }
  })
  app.mount(element)
  return ()=>app.unmount()
}
