/** Trusted, local commands can only request actions through the host's rule route. */
export type LocalCommands = (
  input:string,
  call:<T>(source:string,operation:string,args:Record<string,unknown>)=>Promise<T>
)=>Promise<{text:string;page?:string}>
