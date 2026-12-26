export function sample(op,args) {
  if(op!=='list')throw Error('预览不会保存日程。')
  const day=args.day||'2032-01-01'
  return ['项目周会','整理资料','阅读与复盘'].map((title,i)=>({
    key:String(i),revision:1,data:{title,place:'工作室',category:'工作',notes:'',start:day+'T'+['09','13','16'][i]+':00',end:day+'T'+['10','14','17'][i]+':00'}
  }))
}
