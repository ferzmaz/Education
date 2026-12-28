// Things Blazor cannot do itself: focus, growing fields, scroll memory and dragging with a finger.
window.edu = (() => {
    const places = new Map();
    const grow = () => document.querySelectorAll('textarea.auto').forEach(t => { t.style.height = 'auto'; t.style.height = t.scrollHeight + 2 + 'px'; });
    return {
        focus(id, all) { requestAnimationFrame(() => { const e = document.getElementById(id); if (!e) return; e.focus({ preventScroll: false }); if (all && e.select) e.select(); else if (e.setSelectionRange) try { e.setSelectionRange(e.value.length, e.value.length); } catch { } }); },
        grow() { requestAnimationFrame(grow); },
        shake(id) { const e = document.getElementById(id); if (!e) return; e.classList.remove('shake'); void e.offsetWidth; e.classList.add('shake'); e.focus(); },
        // Going back returns to the same row, a new page starts at the top.
        enter(place, back) {
            const page = document.getElementById('page'); if (!page) return; if (back && places.has(place)) page.scrollTop = places.get(place); else places.delete(place);
            page.addEventListener('scroll', () => places.set(place, page.scrollTop), { passive: true });
        },
        drag(id, target) {
            const box = document.getElementById(id); if (!box) return; const tree = box.dataset.drop === 'tree'; let timer, item, ghost, spot, x = 0, y = 0, startX = 0, startY = 0, scrolling;
            const scroller = () => box.closest('.drawer') || document.getElementById('page');
            const clear = () => box.querySelectorAll('.drop-before,.drop-after,.drop-inside').forEach(e => e.classList.remove('drop-before', 'drop-after', 'drop-inside'));
            const find = () => {
                clear(); spot = null; const under = document.elementFromPoint(x, y); if (!under || !box.contains(under)) return;
                if (tree && under.closest('[data-root]')) { spot = { id: null, mode: 'inside' }; under.closest('[data-root]').classList.add('drop-inside'); return; }
                const row = under.closest('[data-id]'); if (!row || row === item) return; const r = row.getBoundingClientRect(); const part = tree ? (y - r.top) / r.height : (x - r.left) / r.width; const wide = !tree && row.classList.contains('wide'); const at = wide ? (y - r.top) / r.height : part;
                const mode = tree && row.dataset.topic && at > .28 && at < .72 ? 'inside' : at < .5 ? 'before' : 'after'; spot = { id: row.dataset.id, mode }; row.classList.add('drop-' + mode);
            };
            const roll = () => { if (!item) return; const s = scroller(), r = s.getBoundingClientRect(); if (y < r.top + 70) s.scrollTop -= 9; else if (y > r.bottom - 70) s.scrollTop += 9; find(); scrolling = requestAnimationFrame(roll); };
            const lift = () => {
                document.body.classList.add('dragging'); box.classList.add('dragging'); item.classList.add('lifted'); if (navigator.vibrate) navigator.vibrate(18); const look = getComputedStyle(box.closest('.phone')); ghost = document.createElement('div'); ghost.className = 'ghost';
                ghost.textContent = (item.querySelector('.tree-name span') || item.querySelector('b')).textContent; ghost.style.cssText = `left:${x}px;top:${y}px;font-family:${look.fontFamily};font-size:${look.fontSize};background:${look.getPropertyValue('--surface')};color:${look.getPropertyValue('--text')};border:1px solid ${look.getPropertyValue('--accent')}`; document.body.append(ghost); roll();
            };
            const stop = async drop => {
                clearTimeout(timer); if (!ghost) { item = null; return; } cancelAnimationFrame(scrolling); ghost.remove(); ghost = null; const moved = item.dataset.id, to = spot; item.classList.remove('lifted'); item = null; clear(); box.classList.remove('dragging'); document.body.classList.remove('dragging');
                const block = e => { e.stopPropagation(); e.preventDefault(); }; box.addEventListener('click', block, { capture: true, once: true }); setTimeout(() => box.removeEventListener('click', block, true), 350); if (drop && to) await target.invokeMethodAsync('Drop', moved, to.id, to.mode);
            };
            box.addEventListener('touchstart', e => { if (e.touches.length > 1) { stop(false); return; } const row = e.target.closest('[data-id]'); if (!row || e.target.closest('.arrow,.round')) return; item = row; ({ clientX: x, clientY: y } = e.touches[0]); startX = x; startY = y; clearTimeout(timer); timer = setTimeout(lift, 380); }, { passive: true });
            box.addEventListener('touchmove', e => { ({ clientX: x, clientY: y } = e.touches[0]); if (ghost) { e.preventDefault(); ghost.style.left = x + 'px'; ghost.style.top = y + 'px'; } else if (Math.abs(x - startX) > 9 || Math.abs(y - startY) > 9) { clearTimeout(timer); item = null; } }, { passive: false });
            box.addEventListener('touchend', () => stop(true)); box.addEventListener('touchcancel', () => stop(false)); box.addEventListener('contextmenu', e => e.preventDefault());
        }
    };
})();
// Enter in a card field goes on to the next step instead of making a second line.
document.addEventListener('keydown', e => { if (e.key !== 'Enter' || e.repeat && (e.preventDefault(), true) || !e.target.matches || !e.target.matches('textarea.auto')) return; e.preventDefault(); const next = e.target.id === 'card-question' ? document.querySelector('.answer-row textarea') : null; if (next) next.focus(); else e.target.form?.requestSubmit(); });
