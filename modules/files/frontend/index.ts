import { onMounted, ref } from 'vue'
import type { ResourceContext } from '../../../framework/contracts/public/resource'
import type { Entry, ExplorerBindings } from '../contracts/explorer'
import viewCatalog from '../themes/views.json'

export function bindings(context:ResourceContext):ExplorerBindings {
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


export const manifest = {
  id:'files',version:'2.0',viewApi:1,tools:[1,1],operations:['list','search','info','copy','move','rename','batch','duplicates','recycle','mkdir'],
  summary:'工作目录',action:'浏览文件',defaultTitle:'详细列表',event:'reveal', views:viewCatalog.views
}
export async function summary(context:ResourceContext){
  if(!context.root) return {count:0,empty:'选择工作目录后显示文件',lines:[]}
  const {rows}=await context.call<{rows:Entry[]}>('list')
  return {count:rows.length,empty:'目录暂无文件',lines:rows.sort((a,b)=>b.modified.localeCompare(a.modified)).slice(0,3).map(r=>({label:r.path,detail:r.folder?'目录':Math.ceil(r.size/1024)+' KB'}))}
}

export async function refresh(model:ExplorerBindings){ await model.run() }
