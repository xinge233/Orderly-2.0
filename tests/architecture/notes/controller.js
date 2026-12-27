export const manifest = {
  id:'notes', version:'1.0', viewApi:1, tools:[1,1], operations:['list'],
  defaultTitle:'便笺纸', summary:'便笺摘要', action:'打开便笺'
}
export const bindings = () => ({ text:'便笺详情' })
export const canRelease = () => true
export async function summary(context) {
  // Simulate a slow first response so the loading and loaded states are distinct.
  const [rows]=await Promise.all([context.call('list'),new Promise(resolve=>setTimeout(resolve,1200))])
  return { count:rows.length, lines:[], empty:'测试便笺列表已读取' }
}
