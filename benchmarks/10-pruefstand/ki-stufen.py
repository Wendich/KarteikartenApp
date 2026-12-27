# Kauf- und Tiefentraining, alle acht KI-Stufen, 40 Aktien, je 40 Runden, zwei Seeds. Jeder Lauf wird sofort gespeichert, ein Neustart macht weiter.
# Aufruf im Ordner, in dem pst2 (gebauter Prüfstand) liegt. Die Nachprüfung an 40 anderen Aktien lief mit denselben Regeln, nur Tiefentraining.
import subprocess,json,queue,os,random,threading,statistics as st
from concurrent.futures import ThreadPoolExecutor
K=os.path.expanduser('~/.local/share/blueprinthub/kitraining/'); L=json.load(open(K+'prognosen.json'))['liste']; w=random.Random(2712)
da=lambda x:os.path.exists(K+'schaetzung/'+x['s']+'.f64')
A=w.sample([x['s'] for x in L if x.get('fremd') and da(x)],20)+w.sample([x['s'] for x in L if not x.get('fremd') and da(x)],20); FR=set(A[:20])
V=[f'{a}-{b}' for a in(0,1) for b in('aus','klein','kein','raus')]
q=queue.Queue(); [q.put(f'{a}-{a+3},{a+96}-{a+99}') for a in range(56,96,4)]
D='kistuf3.jsonl'; r={}; S=threading.Lock()
if os.path.exists(D):
    for x in map(json.loads,open(D)): r[tuple(x['j'])]=x['d']
def f(j):
    if 'pruef' in r.get(j,{}): return
    s,t,v,e=j; k=q.get()
    try: o=subprocess.run(['taskset','-c',k,'nice','-n','19','dotnet','pst2/pruefstand.dll',s,'1d','3','2026-12-27',str(t),str(e),f'{v}:runden=40,ki={v}'],capture_output=True,text=True,timeout=600).stdout
    except subprocess.TimeoutExpired: o=''
    finally: q.put(k)
    d=json.loads(o.splitlines()[0]) if o.strip() else {'fehler':'abgebrochen oder leer'}
    with S:
        r[j]=d; open(D,'a').write(json.dumps({'j':j,'d':d})+'\n')
J=[(s,t,v,e) for e in(7,11) for t in(0,1) for s in A for v in V]
with ThreadPoolExecutor(10) as p: list(p.map(f,J))
c=lambda x:max(-50,min(50,x)); print(open(K+'schaetzung.json').read())
print('Fehler:',sum('fehler' in d for d in r.values()),[d['fehler'] for d in r.values() if 'fehler' in d][:3])
for t in(0,1):
    z=[s for s in A if all('pruef' in r[s,t,v,e] for v in V for e in(7,11))]
    if len(z)<3: print('zu wenige',t,len(z)); continue
    m=lambda s,v,f:st.mean(f(r[s,t,v,e]) for e in(7,11))
    print('Tief' if t else 'Kauf',len(z),'Aktien, Halten %+.1f, Rückschlag Halten %.1f'%(st.mean(m(s,V[0],lambda d:d['halten']) for s in z),st.mean(m(s,V[0],lambda d:d.get('haltenRueck',0)) for s in z)))
    for v in V:
        d=[m(s,v,lambda x:c(x['pruef']))-m(s,V[0],lambda x:c(x['pruef'])) for s in z]; n=[x for s,x in zip(z,d) if s in FR]
        print(f"  {v:8} Ertrag {st.mean(m(s,v,lambda x:x['pruef']) for s in z):+.1f} Rückschlag {st.mean(m(s,v,lambda x:x['rueck']) for s in z):.1f} gegen ohne KI {st.mean(d):+.1f} ± {2*st.stdev(d)/len(d)**.5:.1f} besser {sum(x>0 for x in d)} schlechter {sum(x<0 for x in d)} nie gesehen {st.mean(n):+.1f}")
