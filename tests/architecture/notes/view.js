import {h} from '/runtime.js'
export const contract = {source:'notes',variant:'default',viewApi:1,version:'1.0'}
export default {props:['model'],render(){return h('h2',{id:'notes-text'},this.model.text)}}
