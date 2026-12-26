/** Built-in resource view v1. All approvals remain in the host. */
export interface ResourceContext {
  readonly root: string | null
  call<T>(operation:string, args?:Record<string,unknown>):Promise<T>
  chooseRoot():Promise<void>
}
export interface SummaryCard {
  count:number
  empty:string
  lines:{label:string;detail:string}[]
}
export interface Controller<T> {
  manifest:{id:string;version:string;viewApi:number;tools:number[];operations:string[]
    defaultTitle:string; alternateTitle:string;summary:string;action:string;event?:string;adaptTo?:string}
  bindings(context:ResourceContext):T
  summary?(context:ResourceContext):Promise<SummaryCard>
  quick?(model:T):void
  refresh?(model:T):Promise<void>
}
