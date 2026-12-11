window.atlas = (() => {
  // Report actual interaction so an idle tab or background render cannot postpone session closure.
  let lastActivity = 0;
  function reportActivity() {
    if (!document.querySelector('.shell') || Date.now() - lastActivity < 60000) return;
    lastActivity = Date.now();
    fetch('/account/activity', {method: 'POST', headers: {'X-Atlas-Activity': '1'}}).catch(() => {});
  }
  for (const event of ['pointerdown', 'keydown', 'scroll']) document.addEventListener(event, reportActivity, {capture: true, passive: true});
  let keyHandler;
  const wired = new WeakMap();
  const stepLists = new WeakSet();
  function point(svg, event) {
    return new DOMPoint(event.clientX,event.clientY).matrixTransform(svg.getScreenCTM().inverse());
  }
  function canvasCamera(svg) {
    const surface = svg.parentElement;
    const output = surface.querySelector('[aria-label="Canvas zoom"]');
    let bounds, center, diagram, scale = 1, manual = false;
    function fit() {
      scale = 1;
      manual = false;
      center = {x:bounds[0] + bounds[2]/2, y:bounds[1] + bounds[3]/2};
      draw();
    }
    function draw() {
      const w = bounds[2]/scale, h = bounds[3]/scale;
      svg.setAttribute('viewBox', [center.x-w/2, center.y-h/2, w, h].join(' '));
      output.textContent = Math.round(scale*100) + '%';
    }
    function sync() {
      const next = svg.dataset.fit;
      if (diagram === svg.dataset.diagram && bounds?.join(' ') === next) return;
      const reset = !manual || diagram !== svg.dataset.diagram;
      diagram = svg.dataset.diagram;
      bounds = next.split(/\s+/).map(Number);
      if (reset) fit(); else draw();
    }
    function zoom(factor, anchor = center) {
      const next = Math.min(8, Math.max(.125, scale * factor));
      const ratio = scale / next;
      center = {x:anchor.x+(center.x-anchor.x)*ratio, y:anchor.y+(center.y-anchor.y)*ratio};
      scale = next;
      manual = true;
      draw();
    }
    function move(dx, dy) {
      center = {x:center.x+dx, y:center.y+dy};
      manual = true;
      draw();
    }
    sync();
    surface.addEventListener('click', e => {
      const op = e.target.closest('[data-camera]')?.dataset.camera;
      if (op === 'fit') fit();
      if (op === 'in' || op === 'out') zoom(op === 'in' ? 1.25 : .8);
    });
    svg.addEventListener('wheel', e => {
      if (!e.ctrlKey && !e.metaKey) return;
      e.preventDefault();
      zoom(Math.exp(-Math.max(-100, Math.min(100, e.deltaY))*.01), point(svg,e));
    }, {passive:false});
    svg.addEventListener('keydown', e => {
      if (e.target !== svg) return;
      const keys = ['ArrowLeft','ArrowUp','ArrowRight','ArrowDown','+','=','-','0'];
      if (!keys.includes(e.key)) return;
      e.preventDefault();
      const step = bounds[2]/scale/12;
      if (e.key === '0') fit();
      else if (e.key === '+' || e.key === '=') zoom(1.25);
      else if (e.key === '-') zoom(.8);
      else move((Number(e.key==='ArrowRight')-Number(e.key==='ArrowLeft'))*step,
                (Number(e.key==='ArrowDown')-Number(e.key==='ArrowUp'))*step);
    });
    return {sync, move};
  }
  return {
    showHistory(dialog) { if (!dialog.open) dialog.showModal(); },
    timeZone: () => Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC",
    flowOrder(list, ref) {
      if (!list || stepLists.has(list)) return;
      stepLists.add(list);
      let drag, hovered;
      function hit(e) {
        const row = document.elementFromPoint(e.clientX,e.clientY)?.closest('[data-step]');
        return row && list.contains(row) ? row : null;
      }
      function finish() {
        hovered?.classList.remove('step-drop');
        list.classList.remove('reordering');
        drag = hovered = null;
      }
      list.addEventListener('pointerdown', e => {
        const grip = e.target.closest('.step-grip');
        if (!grip || e.button !== 0 || drag) return;
        e.preventDefault();
        drag = {step:grip.closest('[data-step]').dataset.step, flow:list.dataset.flow,
          revision:Number(list.dataset.revision), pointer:e.pointerId};
        list.setPointerCapture(e.pointerId);
        list.classList.add('reordering');
      });
      list.addEventListener('pointermove', e => {
        if (drag?.pointer !== e.pointerId) return;
        const row = hit(e);
        if (hovered === row) return;
        hovered?.classList.remove('step-drop');
        hovered = row;
        if (row?.dataset.step !== drag.step) row?.classList.add('step-drop');
      });
      list.addEventListener('pointerup', e => {
        if (drag?.pointer !== e.pointerId) return;
        const target = hit(e);
        const source = drag;
        finish();
        if (target && target.dataset.step !== source.step)
          ref.invokeMethodAsync('ReorderStep',source.flow,source.step,target.dataset.step,source.revision);
      });
      list.addEventListener('lostpointercapture', finish);
      list.addEventListener('pointercancel', finish);
    },
    keys(ref) {
      document.documentElement.dataset.interactive="true";
      this.unkeys();
      keyHandler = e => {
        if (document.querySelector("dialog[open]")) return;
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); ref.invokeMethodAsync('Shortcut'); }
        const surface = document.querySelector('.canvas-wrap:has([data-history])');
        if (surface && !e.target.closest('input,textarea,select,[contenteditable="true"]') &&
            !document.querySelector('.scrim,[aria-modal="true"]') && !e.altKey && (e.metaKey || e.ctrlKey)) {
          const key = e.key.toLowerCase();
          if (key === 'd' && !e.shiftKey) {
            const canvas = wired.get(surface.querySelector('svg.map'));
            if (canvas?.duplicateSelection(!e.repeat)) e.preventDefault();
          }
          if (key === 'z' || (key === 'y' && e.ctrlKey && !e.shiftKey)) {
            e.preventDefault();
            const redo = key === 'y' || e.shiftKey;
            if (!e.repeat) surface.querySelector(redo ? '[data-history="redo"]' : '[data-history="undo"]').click();
          }
        }
        if (e.key === 'Escape') {
          const svg = surface?.querySelector('svg.map');
          if (svg) wired.get(svg)?.clearSelection();
          ref.invokeMethodAsync('Escape');
        }
      };
      document.addEventListener('keydown', keyHandler);
    },
    unkeys(){ if(keyHandler) document.removeEventListener('keydown',keyHandler); keyHandler=null; },
    focusSearch(){ requestAnimationFrame(()=>document.querySelector('#global-search')?.focus()); },
    // The discussion is below the canvas. Focusing its article scrolls it into view and places keyboard users at the thread.
    focusThread(id){ document.getElementById('discussion-' + id)?.focus(); },
    copy(text){return navigator.clipboard.writeText(text);},
    reveal(svg,id,center=false){
      const shape=svg.querySelector('[data-object="'+CSS.escape(id)+'"],[data-edge="'+CSS.escape(id)+'"]');
      const camera=wired.get(svg)?.camera;
      if(!shape || !camera) return;
      const rect=shape.getBoundingClientRect(), viewport=svg.getBoundingClientRect();
      if(!center && rect.left>=viewport.left && rect.right<=viewport.right && rect.top>=viewport.top && rect.bottom<=viewport.bottom) return;
      const target=point(svg,{clientX:(rect.left+rect.right)/2,clientY:(rect.top+rect.bottom)/2});
      const view=svg.viewBox.baseVal;
      camera.move(target.x-view.x-view.width/2,target.y-view.y-view.height/2);
    },
    showZoomChoices(svg, id, focus = false) {
      const picker = document.getElementById(id);
      const trigger = svg.querySelector('[data-zoom-menu="' + CSS.escape(id) + '"]');
      if (!picker || !trigger) return;
      // A pending mouse hover must not replace a chooser opened with the keyboard.
      if (!focus && svg.parentElement.querySelector('.zoom-picker:popover-open:focus-within')) return;
      if (!picker.matches(':popover-open')) picker.showPopover({source:trigger});
      const bounds = trigger.closest('.zoom-controls').getBoundingClientRect();
      const left = Math.max(8, Math.min(bounds.left, innerWidth - picker.offsetWidth - 8));
      const below = bounds.bottom + 3;
      const top = below + picker.offsetHeight <= innerHeight - 8 ? below : Math.max(8, bounds.top - picker.offsetHeight - 3);
      picker.style.left = left + 'px';
      picker.style.top = top + 'px';
      if (focus) picker.querySelector('button')?.focus({preventScroll:true});
    },
    canvas(svg,dotnet,editable,presence){
      if(wired.has(svg)){
        const current=wired.get(svg);
        Object.assign(current,{dotnet,editable,presence});
        current.camera.sync();
        current.syncSelection();
        current.preview?.();
        return;
      }
      const settings={dotnet,editable,presence,camera:canvasCamera(svg)}; wired.set(svg,settings);
      if (svg.dataset.viewer) {
        let over = '', focused = '';
        const object = target => target?.closest?.('[data-object]')?.dataset.object || '';
        settings.preview = () => {
          const id = over || focused || svg.querySelector('[data-inspected]')?.dataset.object;
          for (const edge of svg.querySelectorAll('[data-edge]')) {
            const from = id && edge.dataset.viewFrom === id;
            const to = id && edge.dataset.viewTo === id;
            const both = edge.dataset.viewDirection === 'Bidirectional';
            const directed = edge.dataset.viewDirection !== 'Undirected';
            edge.classList.toggle('viewer-incoming', Boolean(directed && (to || (both && from))));
            edge.classList.toggle('viewer-outgoing', Boolean(directed && (from || (both && to))));
            edge.classList.toggle('viewer-muted', Boolean(id && !from && !to));
          }
        };
        svg.addEventListener('pointerover', e => { const id=object(e.target); if (over!==id) { over=id; settings.preview(); } });
        svg.addEventListener('pointerleave', () => { over=''; settings.preview(); });
        svg.addEventListener('focusin', e => { focused=object(e.target); settings.preview(); });
        svg.addEventListener('focusout', e => { focused=object(e.relatedTarget); settings.preview(); });
        settings.preview();
      }
      let drag=null,last=0,link=null;
      const surface = svg.parentElement;
      let pan, paletteDrag;
      const isBackground = e => !e.target.closest('[data-object],[data-edge],.zoom-controls,.comment-marker');
      function placementPoint(e) {
        const p = point(svg,e);
        const limit = v => Math.round(Math.max(-10000, Math.min(10000,v)));
        return [limit(p.x),limit(p.y)];
      }
      svg.addEventListener('dblclick', e => {
        if (settings.editable && e.button === 0 && isBackground(e))
          settings.dotnet.invokeMethodAsync('FindObjects', ...placementPoint(e));
      });
      surface.addEventListener('keydown', e => {
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'f') {
          e.preventDefault();
          settings.dotnet.invokeMethodAsync('FindObjects', null, null);
        }
      });
      surface.addEventListener('dragstart', e => {
        const option = e.target.closest('.canvas-palette [draggable="true"]');
        if (!option || !settings.editable) return;
        paletteDrag = {existing:!!option.dataset.existingObject, value:option.dataset.existingObject || option.dataset.newType};
        e.dataTransfer.effectAllowed = 'copy';
        e.dataTransfer.setData('text/plain', option.textContent);
      });
      svg.addEventListener('dragover', e => {
        if (paletteDrag && settings.editable) { e.preventDefault(); e.dataTransfer.dropEffect='copy'; }
      });
      svg.addEventListener('drop', e => {
        if (!paletteDrag || !settings.editable) return;
        e.preventDefault();
        const {existing,value}=paletteDrag;
        paletteDrag=null;
        settings.dotnet.invokeMethodAsync('DropObject',existing,value,...placementPoint(e));
      });
      surface.addEventListener('dragend', () => { paletteDrag=null; });
      let hoverTimer;
      surface.addEventListener('pointerover', e => {
        if (e.pointerType !== 'mouse') return;
        const trigger = e.target.closest('[data-zoom-menu]');
        if (!trigger && !e.target.closest('.zoom-picker')) return;
        clearTimeout(hoverTimer);
        if (trigger) hoverTimer = setTimeout(() => this.showZoomChoices(svg, trigger.dataset.zoomMenu), 180);
      });
      surface.addEventListener('pointerout', e => {
        if (e.pointerType !== 'mouse' || !e.target.closest('.zoom-controls,.zoom-picker')) return;
        clearTimeout(hoverTimer);
        hoverTimer = setTimeout(() => {
          const picker = surface.querySelector('.zoom-picker:popover-open');
          if (picker && !picker.matches(':hover,:focus-within')) picker.hidePopover();
        }, 240);
      });
      surface.addEventListener('keydown', e => {
        const trigger = e.target.closest('[data-zoom-menu]');
        if (trigger && e.key === 'ArrowDown') {
          e.preventDefault();
          this.showZoomChoices(svg, trigger.dataset.zoomMenu, true);
        }
      });
      surface.addEventListener('click', e => {
        e.target.closest('.zoom-picker button')?.closest('.zoom-picker').hidePopover();
      });
      const selected = new Set();
      let box, selectMode = false, suppressClick = false;
      const nodes = () => Array.from(svg.querySelectorAll('g[data-object]'));
      function syncSelection() {
        const placed = nodes();
        const present = new Set(placed.map(n => n.dataset.object));
        for (const id of selected) if (!present.has(id)) selected.delete(id);
        for (const n of placed) n.toggleAttribute('data-multi-selected',selected.has(n.dataset.object));
        const count = surface.querySelector('.selection-count');
        const edit = surface.querySelector('[data-edit-selection]');
        if (edit) edit.hidden = !selected.size;
        const duplicate = surface.querySelector('[data-duplicate-selection]');
        if (duplicate) duplicate.hidden = !selected.size;
        if (count) count.textContent = selected.size ? selected.size + ' selected' : '';
        surface.querySelector('[data-select-tool]')?.setAttribute('aria-pressed',String(selectMode));
      }
      settings.duplicateSelection = (invoke, node) => {
        if (!settings.editable) return false;
        const focused = node || document.activeElement?.closest('[data-object]') || svg.querySelector('[data-inspected]');
        const ids = node && !selected.has(node.dataset.object) ? [node.dataset.object] :
          selected.size ? [...selected] : focused ? [focused.dataset.object] : [];
        if (invoke && ids.length) settings.dotnet.invokeMethodAsync('DuplicateObjects',ids);
        return ids.length > 0;
      };
      svg.addEventListener('contextmenu', e => {
        const item = e.target.closest('[data-object],[data-edge]');
        if (!item || e.target.closest('.zoom-controls')) return;
        e.preventDefault();
        if (selected.size > 1 && selected.has(item.dataset.object) && settings.editable)
          settings.dotnet.invokeMethodAsync('EditObjects',[...selected]);
        else settings.dotnet.invokeMethodAsync('InspectItem',item.dataset.object || item.dataset.edge);
      });
      settings.syncSelection = syncSelection;
      settings.clearSelection = () => { selected.clear(); selectMode=false; syncSelection(); };
      function toggle(id) {
        if (selected.has(id)) selected.delete(id); else selected.add(id);
        syncSelection();
      }
      surface.addEventListener('click', e => {
        if (e.target.closest('[data-duplicate-selection]')) { settings.duplicateSelection(true); return; }
        if (e.target.closest('[data-edit-selection]')) {
          if (selected.size && settings.editable) settings.dotnet.invokeMethodAsync('EditObjects',[...selected]);
          return;
        }
        if (!e.target.closest('[data-select-tool]')) return;
        selectMode = !selectMode;
        syncSelection();
        settings.dotnet.invokeMethodAsync('CloseInspector');
        svg.focus({preventScroll:true});
      });
      svg.addEventListener('keydown', e => {
        const node = e.target.closest('[data-object]');
        if (!settings.editable || !node || e.target.closest('.zoom-controls')) return;
        if ((e.key === 'Enter' || e.key === ' ') && (selectMode || e.shiftKey)) {
          e.preventDefault(); e.stopImmediatePropagation();
          toggle(node.dataset.object);
          settings.dotnet.invokeMethodAsync('CloseInspector');
        }
      }, true);
      svg.addEventListener('click', e => {
        if (!suppressClick || e.detail === 0) return;
        suppressClick = false;
        e.preventDefault(); e.stopImmediatePropagation();
      }, true);
      function setBox(end) {
        const x = Math.min(box.start.x, end.x), y = Math.min(box.start.y, end.y);
        const width = Math.abs(box.start.x-end.x), height = Math.abs(box.start.y-end.y);
        for (const [k,v] of Object.entries({x,y,width,height})) box.rect.setAttribute(k,v);
        selected.clear();
        for (const id of box.base) selected.add(id);
        if (width > 1 || height > 1) {
          for (const node of nodes()) {
            const nx = Number(node.dataset.modelX), ny = Number(node.dataset.modelY);
            const body = node.querySelector('.node-body');
            if (nx <= x+width && ny <= y+height && nx+body.width.baseVal.value >= x && ny+body.height.baseVal.value >= y)
              selected.add(node.dataset.object);
          }
        }
        syncSelection();
      }
      function restorePreview() {
        if (!drag) return;
        for (const n of drag.items) n.node.setAttribute('transform','translate('+n.node.dataset.modelX+' '+n.node.dataset.modelY+')');
      }
      function clearLink(){if(link){link.line.remove();link=null;}}
      function trackLink(event){
        const p=point(svg,event);link.line.setAttribute('x2',p.x);link.line.setAttribute('y2',p.y);
      }
      svg.addEventListener('pointerdown', e=>{
        if (box || pan || drag || link || e.target.closest('.zoom-controls')) return;
        suppressClick=false;
        if (settings.editable && e.button===0 && (e.shiftKey || selectMode) && isBackground(e)) {
          const rect = document.createElementNS(svg.namespaceURI,'rect');
          rect.setAttribute('class','selection-box');
          svg.appendChild(rect);
          box = {id:e.pointerId, start:point(svg,e), rect, base:e.shiftKey ? [...selected] : [], previous:[...selected]};
          setBox(box.start); svg.setPointerCapture(e.pointerId); svg.focus({preventScroll:true});
          settings.dotnet.invokeMethodAsync('CloseInspector');
          return;
        }
        if (e.button===1 || (e.button===0 && isBackground(e))) {
          svg.focus({preventScroll:true});
          if (e.button===0) { selected.clear(); syncSelection(); }
          pan={id:e.pointerId,x:e.clientX,y:e.clientY};
          svg.setPointerCapture(e.pointerId);
          if (e.button===1) e.preventDefault();
          return;
        }
        const handle=e.target.closest('[data-port],[data-endpoint]');
        if(settings.editable&&handle&&e.button===0){
          const p=point(svg,e),line=document.createElementNS(svg.namespaceURI,'line');
          line.setAttribute('stroke','#0a7d85');line.setAttribute('stroke-width','2');line.style.pointerEvents='none';
          line.setAttribute('x1',p.x);line.setAttribute('y1',p.y);svg.appendChild(line);
          link={handle,line};trackLink(e);svg.setPointerCapture(e.pointerId);e.preventDefault();return;
        }
        const node=e.target.closest('[data-object]');
        if(!settings.editable||!node||e.button!==0)return;
        const id=node.dataset.object, toggleOnClick=e.shiftKey || selectMode;
        if (!toggleOnClick && !selected.has(id)) { selected.clear(); syncSelection(); }
        const items=(selected.has(id) ? nodes().filter(n => selected.has(n.dataset.object)) : [node])
          .map(n => ({node:n,object:n.dataset.object,x:Number(n.dataset.modelX),y:Number(n.dataset.modelY)}));
        drag={id,pointer:e.pointerId,p:point(svg,e),clientX:e.clientX,clientY:e.clientY,items,toggleOnClick,dx:0,dy:0,moving:false};
        node.setPointerCapture(e.pointerId);
      });
      svg.addEventListener('pointermove',e=>{
        if (box && box.id===e.pointerId) { setBox(point(svg,e)); return; }
        if (pan && e.pointerId===pan.id) {
          const previous=point(svg,{clientX:pan.x,clientY:pan.y}), current=point(svg,e);
          settings.camera.move(previous.x-current.x, previous.y-current.y);
          pan.x=e.clientX; pan.y=e.clientY;
          return;
        }
        if(link){trackLink(e);return;}const p=point(svg,e);
        if(drag && drag.pointer===e.pointerId){
          if (Math.hypot(e.clientX-drag.clientX,e.clientY-drag.clientY)>3) drag.moving=true;
          if (!drag.moving) return;
          const limit = (delta, key) => drag.items.reduce((v,n) => Math.max(-10000-n[key],Math.min(10000-n[key],v)), Math.round(delta));
          drag.dx=limit(p.x-drag.p.x,'x'); drag.dy=limit(p.y-drag.p.y,'y');
          for (const n of drag.items) n.node.setAttribute('transform','translate('+(n.x+drag.dx)+' '+(n.y+drag.dy)+')');
        }
        if(settings.presence&&Date.now()-last>220){last=Date.now();settings.dotnet.invokeMethodAsync('MovePointer',p.x,p.y).catch(()=>{});}
      });
      svg.addEventListener('pointerup',e=>{
        if (box && box.id===e.pointerId) { setBox(point(svg,e)); box.rect.remove(); box=null; suppressClick=true; return; }
        if(pan && e.pointerId===pan.id){pan=null;return;}if(link){
        const target=document.elementFromPoint(e.clientX,e.clientY)?.closest('[data-object]')?.dataset.object;
        const h=link.handle;clearLink();if(!target)return;
        const edge=h.closest('[data-edge]')?.dataset.edge||'';
        const from=h.dataset.port||(h.dataset.endpoint==='from'?target:h.dataset.from);
        const to=h.dataset.endpoint==='from'?h.dataset.to:target;
        settings.dotnet.invokeMethodAsync('Connect',from,to,edge);return;
      }
        if (!drag || drag.pointer!==e.pointerId) return;
        const d=drag;
        restorePreview(); drag=null;
        if (d.moving) {
          suppressClick=true;
          if (d.dx || d.dy) settings.dotnet.invokeMethodAsync('MoveSelection',d.items.map(({object,x,y})=>({object,x,y,zoom:''})),d.dx,d.dy);
        } else if (d.toggleOnClick) {
          suppressClick=true; toggle(d.id);
          settings.dotnet.invokeMethodAsync('CloseInspector');
        } else if (selected.size) { selected.clear(); syncSelection(); }
      });
      svg.addEventListener('pointercancel',()=>{
        pan=null; clearLink(); restorePreview(); drag=null;
        if (box) {
          selected.clear(); for (const id of box.previous) selected.add(id);
          box.rect.remove(); box=null; syncSelection();
        }
      });
      // Expose completion of canvas wiring so consumers can wait for interaction handlers instead of racing prerendered controls.
      svg.dataset.canvasReady = 'true';
    }
  };
})();
