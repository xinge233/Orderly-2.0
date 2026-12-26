import type {ThemePack} from '../../framework/contracts/public/theme'
import base from './default/theme.json'
import alternate from './night/theme.json'
import landscape from './default/Landscape.vue'
import sky from './night/Sky.vue'
import './default/styles.css'
import './default/workbench.css'
import './night/night.css'

export const shells=[
  {pack:base as ThemePack,dark:false,art:landscape,scene:'山水与飞鸟'},
  {pack:alternate as ThemePack,dark:true,art:sky,scene:'星轨与流星'}
]
export const initial=shells[0].pack
export const family=(pack:ThemePack)=>shells.find(x=>x.pack.id===pack.base)
