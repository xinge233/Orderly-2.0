export function sample(op) {
  if(!['list','search'].includes(op))throw Error('预览不会操作真实文件。')
  return {skipped:0,rows:['设计素材','项目文稿','旅行笔记.md','清单.csv','工作计划.pdf','封面.png'].map((path,i)=>({
    path,folder:i<2,size:(i+1)*12345,modified:'2032-01-01T08:00:00'
  }))}
}
