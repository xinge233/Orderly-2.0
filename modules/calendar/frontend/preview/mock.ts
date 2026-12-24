import type { Entry } from '../../contracts/view'
import { mount } from '../index'
import '../../../../themes/global/default/styles.css'

const view = mount(document.querySelector('#preview')!, {
  edition: '1.0', preview: true,
  manage() { alert('独立预览不连接桌面宿主。') },
  async call(tool, { date }) {
    if (tool !== 'calendar_agenda') throw new Error('未知工具')
    const items:Entry[]=[
      {id:'focus',title:'整理设计灵感',start:'09:00',end:'09:45',place:'个人工作区',category:'专注'},
      {id:'sync',title:'归序 · 设计评审',start:'10:30',end:'11:30',place:'松木会议室',category:'会议'},
      {id:'read',title:'阅读与笔记',start:'14:00',end:'15:30',place:'图书馆',category:'专注'},
      {id:'walk',title:'沿河慢跑',start:'18:00',end:'18:40',place:'滨河步道',category:'生活'}
    ]
    return { date, edition: '1.0', items }
  }
})
void view.refresh()
