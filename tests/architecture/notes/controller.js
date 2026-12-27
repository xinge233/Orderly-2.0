export const manifest = {
  id:'notes', version:'1.0', viewApi:1, tools:[1,1], operations:['list'],
  defaultTitle:'便笺纸', summary:'便笺摘要', action:'打开便笺'
}
export const bindings = () => ({ text:'便笺详情' })
export const canRelease = () => true
export async function summary(context) {
  const rows=await context.call('list')
  return { count:rows.length, lines:[], empty:'测试便笺列表已读取' }
}
