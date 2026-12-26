import {parseLocal} from './local'
import type {LocalCommands} from '../../../framework/contracts/public/local'

export const run: LocalCommands = async (input,call)=>{
  const plan=parseLocal(input)
  if(plan.kind==='help')return {text:plan.message}
  if(plan.kind==='unknown')return {text:'暂时无法用离线规则处理。输入“帮助”查看示例。没有向云端发送内容。'}
  if(plan.kind==='open')return {page:plan.page,text:'已打开页面。'}
  if(plan.kind==='agenda'){
    const rows=await call<{data:{start:string;end:string;title:string}}[]>('schedule','list',{day:plan.date})
    return {text:[plan.date+' · '+(rows.length?rows.length+' 项安排':'没有安排'),
      ...rows.slice(0,32).map(r=>r.data.start.slice(11)+' – '+r.data.end.slice(11)+'    '+r.data.title),
      ...(rows.length>32?['其余安排请在日程中查看。']:[])].join('\n')}
  }
  if(plan.kind==='search'){
    const {rows,skipped}=await call<{rows:{path:string}[];skipped:number}>('files','search',{query:plan.keyword})
    return {text:['匹配 '+rows.length+' 项'+(skipped?'，跳过 '+skipped+' 项':''),
      ...rows.slice(0,32).map(r=>r.path),...(rows.length>32?['仅显示前 32 项。']:[])].join('\n')}
  }
  const change=await call<{state:string}>('schedule','create',{title:plan.title,start:plan.start,end:plan.end})
  if(change.state!=='pending')throw Error('请在操作与恢复中核对结果。')
  return {text:'已生成一条新建日程的预览，尚未写入。请在下方核对或放弃。'}
}
