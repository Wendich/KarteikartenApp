"""Welche Eingabe hilft der KI? Je Variante drei Netze auf derselben Aufteilung, verglichen mit „ohne“ (Aufruf: vast.sh test)."""
# Hilft eine Eingabe? Je Variante dieselbe Aufteilung und dieselben Prüftage; Fehler je Monat, damit gemeinsame Tage nicht als viele Beweise zählen
import sys,time,json,os; sys.path.insert(0,os.path.dirname(os.path.abspath(__file__))); art=sys.argv[1]; sys.argv=['x']
import numpy as np, torch, trainieren as t

V={'ohne':[], **{x:[x] for x in('vix','volumen','zins','oel','dollar','gleiche','termine')}, 'alle':['vix','volumen','zins','oel','dollar','gleiche','termine']}
if len(os.environ.get('VAR',''))>0: V={k:(k.split('+') if k!='ohne' else []) if k!='alle' else V['alle'] for k in os.environ['VAR'].split(',')}
R={}
def fehler(v,d,teil):
    i=d.teile[teil]; e=((v-d.Y[i,:2])**2).cpu().numpy(); m=((d.tage[i.cpu().numpy()].astype('datetime64[D]')).astype('datetime64[M]')).astype(int); return e,m
def zeigen(name,W):
    for teil in('pruef','test','fremd'):
        z=[]
        for h in(0,1):
            (a,m),(b,_)=R['ohne'][teil],W[teil]
            q=[(a[m==x,h].mean()-b[m==x,h].mean())/a[:,h].mean()*100 for x in np.unique(m)]; z.append(f"{np.mean(q):+.2f} ±{np.std(q)/len(q)**.5:.2f} ({sum(x>0 for x in q)}/{len(q)} Monate)")
        print(f"{name:9}{teil:6} 5 Tage {z[0]:34} 20 Tage {z[1]}",flush=True)
for name,ex in V.items():
    t.EXTRA[:]=ex; a=time.time(); d=t.Daten()
    if art=='formel': W={k:fehler(d.basis[d.teile[k]],d,k) for k in d.teile}
    else:
        netze=[]
        for w in range(int(os.environ.get('WURF','3'))):
            torch.manual_seed(w); A=t.aufbau(1); n=t.Netz(d.F,d.H.shape[1],A).to(t.G); o=torch.optim.AdamW(n.parameters(),A['tempo'],weight_decay=A['bremse'],betas=(.9,.98))
            r={k:v.clone() for k,v in n.state_dict().items()}; best=(-9,None)
            for s in range(1000):
                for g in o.param_groups: g['lr']=A['tempo']*min(1,(s+1)/500)
                i=d.lern_g[torch.randint(len(d.lern_g),(1024,),device=t.G)]; l=t.verlust(n,d,i); o.zero_grad(set_to_none=True); l.backward(); torch.nn.utils.clip_grad_norm_(n.parameters(),1.); o.step()
                with torch.no_grad(): torch._foreach_lerp_(list(r.values()),list(n.state_dict().values()),1-min(.998,(s+1)/(s+10)))
                if s%250==249:
                    e={k:v.clone() for k,v in n.state_dict().items()}; n.load_state_dict(r); p=t.messen(n,d,'pruef')['note']
                    if p>best[0]: best=(p,{k:v.clone() for k,v in r.items()})
                    n.load_state_dict(e)
            n.load_state_dict(best[1]); netze.append(n)
        M=t.Mannschaft(netze).eval()
        with torch.no_grad(): W={k:fehler(torch.cat([t.vorhersage(M,d,b)[0] for b in d.teile[k].split(4096)]),d,k) for k in d.teile}
    if name=='ohne': R['ohne']=W; print(art,'ohne: Aktien',len(d.info),'mittlerer Fehler',{k:W[k][0].mean(0).round(4).tolist() for k in W},flush=True)
    else: zeigen(name,W)
    print(f"   [{name} {time.time()-a:.0f} s, {d.F} Eingaben]",flush=True); del d; torch.cuda.empty_cache()
