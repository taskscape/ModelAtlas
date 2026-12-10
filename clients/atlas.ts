/** Typed client for the Model Atlas REST interface. Requires fetch (Node 20+ or a browser). */
export type Resource = 'objects'|'connections'|'diagrams'|'flows'|'decisions'|'domains'|'taxonomy';
export interface Item {id:string; name:string;}
export interface Command { action:string; fields:Record<string,string>; id?:string; }
export class Atlas {
  constructor(private base:string, private landscape:string, private key:string, private version='latest') {}
  private async request(resource:string, method='GET', body?:unknown) {
    const url=new URL('/v1/landscapes/'+encodeURIComponent(this.landscape)+'/versions/'+encodeURIComponent(this.version)+'/'+resource,this.base);
    const response=await fetch(url,{method,headers:{Authorization:'Bearer '+this.key,'Content-Type':'application/json'},body:body===undefined?undefined:JSON.stringify(body)});
    if(!response.ok)throw new Error(response.status+' '+await response.text());return response.json();
  }
  list<T extends Item=Item>(resource:Resource):Promise<T[]>{return this.request(resource);}
  execute(command:Command):Promise<{id:string;message:string}>{return this.request('commands','POST',{id:'',...command});}
}

