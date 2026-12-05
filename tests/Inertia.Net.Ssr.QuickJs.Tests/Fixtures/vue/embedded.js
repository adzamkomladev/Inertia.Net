(function() {
	// \0rolldown/runtime.js
	var __defProp = Object.defineProperty;
	var __exportAll = (all, no_symbols) => {
		let target = {};
		for (var name in all) __defProp(target, name, {
			get: all[name],
			enumerable: true
		});
		if (!no_symbols) __defProp(target, Symbol.toStringTag, { value: "Module" });
		return target;
	};
	// node_modules/@vue/shared/dist/shared.esm-bundler.js
	/**
	* @vue/shared v3.5.47
	* (c) 2018-present Yuxi (Evan) You and Vue contributors
	* @license MIT
	**/
	// @__NO_SIDE_EFFECTS__
	function makeMap(str) {
		const map = /* @__PURE__ */ Object.create(null);
		for (const key of str.split(",")) map[key] = 1;
		return (val) => val in map;
	}
	var EMPTY_OBJ = {};
	var EMPTY_ARR = [];
	var NOOP = () => {};
	var NO = () => false;
	var isOn = (key) => key.charCodeAt(0) === 111 && key.charCodeAt(1) === 110 && (key.charCodeAt(2) > 122 || key.charCodeAt(2) < 97);
	var isModelListener = (key) => key.startsWith("onUpdate:");
	var extend = Object.assign;
	var remove$1 = (arr, el) => {
		const i = arr.indexOf(el);
		if (i > -1) arr.splice(i, 1);
	};
	var hasOwnProperty$2 = Object.prototype.hasOwnProperty;
	var hasOwn$1 = (val, key) => hasOwnProperty$2.call(val, key);
	var isArray = Array.isArray;
	var isMap = (val) => toTypeString(val) === "[object Map]";
	var isSet = (val) => toTypeString(val) === "[object Set]";
	var isDate = (val) => toTypeString(val) === "[object Date]";
	var isFunction = (val) => typeof val === "function";
	var isString = (val) => typeof val === "string";
	var isSymbol$1 = (val) => typeof val === "symbol";
	var isObject$1 = (val) => val !== null && typeof val === "object";
	var isPromise = (val) => {
		return (isObject$1(val) || isFunction(val)) && isFunction(val.then) && isFunction(val.catch);
	};
	var objectToString = Object.prototype.toString;
	var toTypeString = (value) => objectToString.call(value);
	var toRawType = (value) => {
		return toTypeString(value).slice(8, -1);
	};
	var isPlainObject$3 = (val) => toTypeString(val) === "[object Object]";
	var isIntegerKey = (key) => isString(key) && key !== "NaN" && key[0] !== "-" && "" + parseInt(key, 10) === key;
	var isReservedProp = /* @__PURE__ */ makeMap(",key,ref,ref_for,ref_key,onVnodeBeforeMount,onVnodeMounted,onVnodeBeforeUpdate,onVnodeUpdated,onVnodeBeforeUnmount,onVnodeUnmounted");
	var STRING_CACHE_MAX_SIZE = 1e4;
	var cacheStringFunction = (fn) => {
		let cache = /* @__PURE__ */ Object.create(null);
		let size = 0;
		return ((str) => {
			const hit = cache[str];
			if (hit !== void 0) return hit;
			if (++size > STRING_CACHE_MAX_SIZE) {
				cache = /* @__PURE__ */ Object.create(null);
				size = 1;
			}
			return cache[str] = fn(str);
		});
	};
	var camelizeRE = /-\w/g;
	var camelize = /* @__PURE__ */ cacheStringFunction((str) => {
		return str.replace(camelizeRE, (c) => c.slice(1).toUpperCase());
	});
	var hyphenateRE = /\B([A-Z])/g;
	var hyphenate = /* @__PURE__ */ cacheStringFunction((str) => str.replace(hyphenateRE, "-$1").toLowerCase());
	var capitalize = /* @__PURE__ */ cacheStringFunction((str) => {
		return str.charAt(0).toUpperCase() + str.slice(1);
	});
	var toHandlerKey = /* @__PURE__ */ cacheStringFunction((str) => {
		return str ? `on${capitalize(str)}` : ``;
	});
	var hasChanged = (value, oldValue) => !Object.is(value, oldValue);
	var invokeArrayFns = (fns, ...arg) => {
		for (let i = 0; i < fns.length; i++) fns[i](...arg);
	};
	var def = (obj, key, value, writable = false) => {
		Object.defineProperty(obj, key, {
			configurable: true,
			enumerable: false,
			writable,
			value
		});
	};
	var looseToNumber = (val) => {
		const n = parseFloat(val);
		return isNaN(n) ? val : n;
	};
	var _globalThis;
	var getGlobalThis = () => {
		return _globalThis || (_globalThis = typeof globalThis !== "undefined" ? globalThis : typeof self !== "undefined" ? self : typeof window !== "undefined" ? window : typeof global !== "undefined" ? global : {});
	};
	function normalizeStyle(value) {
		if (isArray(value)) {
			const res = {};
			for (let i = 0; i < value.length; i++) {
				const item = value[i];
				const normalized = isString(item) ? parseStringStyle(item) : normalizeStyle(item);
				if (normalized) for (const key in normalized) res[key] = normalized[key];
			}
			return res;
		} else if (isString(value) || isObject$1(value)) return value;
	}
	var listDelimiterRE = /;(?![^(]*\))/g;
	var propertyDelimiterRE = /:([^]+)/;
	var styleCommentRE = /"(?:[^"\\]|\\[^])*"|'(?:[^'\\]|\\[^])*'|\\[^]|\/\*[^]*?\*\//g;
	function parseStringStyle(cssText) {
		const ret = {};
		cssText.replace(styleCommentRE, (match) => match.startsWith("/*") ? "" : match).split(listDelimiterRE).forEach((item) => {
			if (item) {
				const tmp = item.split(propertyDelimiterRE);
				tmp.length > 1 && (ret[tmp[0].trim()] = tmp[1].trim());
			}
		});
		return ret;
	}
	var vendorPrefixRE = /^(?:webkit|moz|ms)-/;
	function stringifyStyle(styles) {
		if (!styles) return "";
		if (isString(styles)) return styles;
		let ret = "";
		for (const key in styles) {
			const value = styles[key];
			if (isString(value) || typeof value === "number") {
				let normalizedKey = key.startsWith(`--`) ? key : hyphenate(key);
				if (vendorPrefixRE.test(normalizedKey)) normalizedKey = `-${normalizedKey}`;
				ret += `${normalizedKey}:${value};`;
			}
		}
		return ret;
	}
	function normalizeClass(value) {
		let res = "";
		if (isString(value)) res = value;
		else if (isArray(value)) for (let i = 0; i < value.length; i++) {
			const normalized = normalizeClass(value[i]);
			if (normalized) res += normalized + " ";
		}
		else if (isObject$1(value)) {
			for (const name in value) if (value[name]) res += name + " ";
		}
		return res.trim();
	}
	var SVG_TAGS = "svg,animate,animateMotion,animateTransform,circle,clipPath,color-profile,defs,desc,discard,ellipse,feBlend,feColorMatrix,feComponentTransfer,feComposite,feConvolveMatrix,feDiffuseLighting,feDisplacementMap,feDistantLight,feDropShadow,feFlood,feFuncA,feFuncB,feFuncG,feFuncR,feGaussianBlur,feImage,feMerge,feMergeNode,feMorphology,feOffset,fePointLight,feSpecularLighting,feSpotLight,feTile,feTurbulence,filter,foreignObject,g,hatch,hatchpath,image,line,linearGradient,marker,mask,mesh,meshgradient,meshpatch,meshrow,metadata,mpath,path,pattern,polygon,polyline,radialGradient,rect,set,solidcolor,stop,switch,symbol,text,textPath,title,tspan,unknown,use,view";
	var VOID_TAGS = "area,base,br,col,embed,hr,img,input,link,meta,param,source,track,wbr";
	var isSVGTag = /* @__PURE__ */ makeMap(SVG_TAGS);
	var isVoidTag = /* @__PURE__ */ makeMap(VOID_TAGS);
	var specialBooleanAttrs = `itemscope,allowfullscreen,disablepictureinpicture,disableremoteplayback,formnovalidate,ismap,nomodule,novalidate,playsinline,readonly`;
	var isSpecialBooleanAttr = /* @__PURE__ */ makeMap(specialBooleanAttrs);
	var isBooleanAttr = /* @__PURE__ */ makeMap(specialBooleanAttrs + `,async,autofocus,autoplay,controls,default,defer,disabled,inert,loop,open,required,reversed,scoped,seamless,checked,muted,multiple,selected,webkitdirectory`);
	function includeBooleanAttr(value) {
		return !!value || value === "";
	}
	var unsafeAttrCharRE = /[>/="'\u0009\u000a\u000c\u000d\u0020]/;
	function isSSRSafeAttrName(name) {
		const isUnsafe = unsafeAttrCharRE.test(name);
		if (isUnsafe) console.error(`unsafe attribute name: ${name}`);
		return !isUnsafe;
	}
	var propsToAttrMap = /* @__PURE__ */ extend(/* @__PURE__ */ Object.create(null), {
		acceptCharset: "accept-charset",
		className: "class",
		htmlFor: "for",
		httpEquiv: "http-equiv"
	});
	function isRenderableAttrValue(value) {
		if (value == null) return false;
		const type = typeof value;
		return type === "string" || type === "number" || type === "boolean" || type === "bigint";
	}
	var escapeRE = /["'&<>]/;
	function escapeHtml(string) {
		const str = "" + string;
		const match = escapeRE.exec(str);
		if (!match) return str;
		let html = "";
		let escaped;
		let index;
		let lastIndex = 0;
		for (index = match.index; index < str.length; index++) {
			switch (str.charCodeAt(index)) {
				case 34:
					escaped = "&quot;";
					break;
				case 38:
					escaped = "&amp;";
					break;
				case 39:
					escaped = "&#39;";
					break;
				case 60:
					escaped = "&lt;";
					break;
				case 62:
					escaped = "&gt;";
					break;
				default: continue;
			}
			if (lastIndex !== index) html += str.slice(lastIndex, index);
			lastIndex = index + 1;
			html += escaped;
		}
		return lastIndex !== index ? html + str.slice(lastIndex, index) : html;
	}
	var commentStripRE = /^(?:-?>)+|<!--|-->|--!>|<!-$/g;
	function escapeHtmlComment(src) {
		let prev;
		do {
			prev = src;
			src = src.replace(commentStripRE, "");
		} while (src !== prev);
		return src;
	}
	function looseCompareArrays(a, b, seen) {
		if (a.length !== b.length) return false;
		let equal = true;
		for (let i = 0; equal && i < a.length; i++) equal = looseEqual(a[i], b[i], seen);
		return equal;
	}
	function looseCompareCollections(a, b, seen) {
		if (a.size !== b.size) return false;
		const candidates = Array.from(b);
		const matched = new Uint8Array(candidates.length);
		for (const item of a) {
			let index = -1;
			for (let i = 0; i < candidates.length; i++) if (!matched[i] && looseEqual(item, candidates[i], seen)) {
				index = i;
				break;
			}
			if (index < 0) return false;
			matched[index] = 1;
		}
		return true;
	}
	function looseCompareObjects(a, b, seen) {
		let aValidType = isMap(a);
		let bValidType = isMap(b);
		if (aValidType || bValidType) return aValidType && bValidType ? looseCompareCollections(a, b, seen) : false;
		aValidType = isSet(a);
		bValidType = isSet(b);
		if (aValidType || bValidType) return aValidType && bValidType ? looseCompareCollections(a, b, seen) : false;
		if (Object.keys(a).length !== Object.keys(b).length) return false;
		for (const key in a) {
			const aHasKey = hasOwn$1(a, key);
			const bHasKey = hasOwn$1(b, key);
			if (aHasKey && !bHasKey || !aHasKey && bHasKey || !looseEqual(a[key], b[key], seen)) return false;
		}
		return toComparableString(a) === toComparableString(b);
	}
	function looseCompareNested(a, b, seen, compare) {
		if (!seen) seen = [/* @__PURE__ */ new Map(), /* @__PURE__ */ new Map()];
		const [seenA, seenB] = seen;
		if (seenA.has(a) || seenB.has(b)) return seenA.get(a) === b && seenB.get(b) === a;
		seenA.set(a, b);
		seenB.set(b, a);
		const equal = compare(a, b, seen);
		seenA.delete(a);
		seenB.delete(b);
		return equal;
	}
	function looseEqual(a, b, seen) {
		if (a === b) return true;
		let aValidType = isDate(a);
		let bValidType = isDate(b);
		if (aValidType || bValidType) return aValidType && bValidType ? a.getTime() === b.getTime() : false;
		aValidType = isSymbol$1(a);
		bValidType = isSymbol$1(b);
		if (aValidType || bValidType) return a === b;
		aValidType = isArray(a);
		bValidType = isArray(b);
		if (aValidType || bValidType) return aValidType && bValidType ? looseCompareNested(a, b, seen, looseCompareArrays) : false;
		aValidType = isObject$1(a);
		bValidType = isObject$1(b);
		if (aValidType || bValidType) {
			if (!aValidType || !bValidType) return false;
			return looseCompareNested(a, b, seen, looseCompareObjects);
		}
		return String(a) === String(b);
	}
	function looseIndexOf(arr, val) {
		return arr.findIndex((item) => looseEqual(item, val));
	}
	function toComparableString(value) {
		return Object.getPrototypeOf(value) === null && value[Symbol.toPrimitive] == null && typeof value.toString !== "function" && typeof value.valueOf !== "function" ? toTypeString(value) : String(value);
	}
	var isRef$1 = (val) => {
		return !!(val && val["__v_isRef"] === true);
	};
	var toDisplayString = (val) => {
		return isString(val) ? val : val == null ? "" : isArray(val) || isObject$1(val) && (val.toString === objectToString || !isFunction(val.toString)) ? isRef$1(val) ? toDisplayString(val.value) : JSON.stringify(val, replacer, 2) : String(val);
	};
	var replacer = (_key, val) => {
		if (isRef$1(val)) return replacer(_key, val.value);
		else if (isMap(val)) return { [`Map(${val.size})`]: [...val.entries()].reduce((entries, [key, val2], i) => {
			entries[stringifySymbol(key, i) + " =>"] = val2;
			return entries;
		}, {}) };
		else if (isSet(val)) return { [`Set(${val.size})`]: [...val.values()].map((v) => stringifySymbol(v)) };
		else if (isSymbol$1(val)) return stringifySymbol(val);
		else if (isObject$1(val) && !isArray(val) && !isPlainObject$3(val)) return String(val);
		return val;
	};
	var stringifySymbol = (v, i = "") => {
		var _a;
		return isSymbol$1(v) ? `Symbol(${(_a = v.description) != null ? _a : i})` : v;
	};
	function normalizeCssVarValue(value) {
		if (value == null) return "initial";
		if (typeof value === "string") return value === "" ? " " : value;
		if (typeof value !== "number" || !Number.isFinite(value)) {}
		return String(value);
	}
	// node_modules/@vue/reactivity/dist/reactivity.esm-bundler.js
	/**
	* @vue/reactivity v3.5.47
	* (c) 2018-present Yuxi (Evan) You and Vue contributors
	* @license MIT
	**/
	var activeEffectScope;
	var EffectScope = class {
		constructor(detached = false) {
			this.detached = detached;
			/**
			* @internal
			*/
			this._active = true;
			/**
			* @internal track `on` calls, allow `on` call multiple times
			*/
			this._on = 0;
			/**
			* @internal
			*/
			this.effects = [];
			/**
			* @internal
			*/
			this.cleanups = [];
			this._isPaused = false;
			this._warnOnRun = true;
			this.__v_skip = true;
			if (!detached && activeEffectScope) {
				if (activeEffectScope.active) {
					this.parent = activeEffectScope;
					this.index = (activeEffectScope.scopes || (activeEffectScope.scopes = [])).push(this) - 1;
				} else {
					this._active = false;
					this._warnOnRun = false;
				}
			}
		}
		get active() {
			return this._active;
		}
		pause() {
			if (this._active) {
				this._isPaused = true;
				let i, l;
				if (this.scopes) {
					const scopes = this.scopes.slice();
					for (i = 0, l = scopes.length; i < l; i++) scopes[i].pause();
				}
				for (i = 0, l = this.effects.length; i < l; i++) this.effects[i].pause();
			}
		}
		/**
		* Resumes the effect scope, including all child scopes and effects.
		*/
		resume() {
			if (this._active) {
				if (this._isPaused) {
					this._isPaused = false;
					let i, l;
					if (this.scopes) {
						const scopes = this.scopes.slice();
						for (i = 0, l = scopes.length; i < l; i++) scopes[i].resume();
					}
					const effects = this.effects.slice();
					for (i = 0, l = effects.length; i < l; i++) effects[i].resume();
				}
			}
		}
		run(fn) {
			if (this._active) {
				const currentEffectScope = activeEffectScope;
				try {
					activeEffectScope = this;
					return fn();
				} finally {
					activeEffectScope = currentEffectScope;
				}
			}
		}
		/**
		* This should only be called on non-detached scopes
		* @internal
		*/
		on() {
			if (++this._on === 1) {
				this.prevScope = activeEffectScope;
				activeEffectScope = this;
			}
		}
		/**
		* This should only be called on non-detached scopes
		* @internal
		*/
		off() {
			if (this._on > 0 && --this._on === 0) {
				if (activeEffectScope === this) activeEffectScope = this.prevScope;
				else {
					let current = activeEffectScope;
					while (current) {
						if (current.prevScope === this) {
							current.prevScope = this.prevScope;
							break;
						}
						current = current.prevScope;
					}
				}
				this.prevScope = void 0;
			}
		}
		stop(fromParent) {
			if (this._active) {
				this._active = false;
				let i, l;
				for (i = 0, l = this.effects.length; i < l; i++) this.effects[i].stop();
				this.effects.length = 0;
				for (i = 0, l = this.cleanups.length; i < l; i++) this.cleanups[i]();
				this.cleanups.length = 0;
				if (this.scopes) {
					const scopes = this.scopes.slice();
					for (i = 0, l = scopes.length; i < l; i++) scopes[i].stop(true);
					this.scopes.length = 0;
				}
				if (!this.detached && this.parent && !fromParent) {
					const last = this.parent.scopes.pop();
					if (last && last !== this) {
						this.parent.scopes[this.index] = last;
						last.index = this.index;
					}
				}
				this.parent = void 0;
			}
		}
	};
	function getCurrentScope() {
		return activeEffectScope;
	}
	function onScopeDispose(fn, failSilently = false) {
		if (activeEffectScope) {
			if (activeEffectScope.active) activeEffectScope.cleanups.push(fn);
			else fn();
		}
	}
	var activeSub;
	var pausedQueueEffects = /* @__PURE__ */ new WeakSet();
	var ReactiveEffect = class {
		constructor(fn) {
			this.fn = fn;
			/**
			* @internal
			*/
			this.deps = void 0;
			/**
			* @internal
			*/
			this.depsTail = void 0;
			/**
			* @internal
			*/
			this.flags = 5;
			/**
			* @internal
			*/
			this.next = void 0;
			/**
			* @internal
			*/
			this.cleanup = void 0;
			this.scheduler = void 0;
			if (activeEffectScope) {
				if (activeEffectScope.active) activeEffectScope.effects.push(this);
				else this.flags &= -2;
			}
		}
		pause() {
			this.flags |= 64;
		}
		resume() {
			if (this.flags & 64) {
				this.flags &= -65;
				if (pausedQueueEffects.has(this)) {
					pausedQueueEffects.delete(this);
					this.trigger();
				}
			}
		}
		/**
		* @internal
		*/
		notify() {
			if (this.flags & 2 && !(this.flags & 32)) return;
			if (!(this.flags & 8)) batch(this);
		}
		run() {
			if (!(this.flags & 1)) return this.fn();
			this.flags |= 2;
			cleanupEffect(this);
			prepareDeps(this);
			const prevEffect = activeSub;
			const prevShouldTrack = shouldTrack;
			activeSub = this;
			shouldTrack = true;
			try {
				return this.fn();
			} finally {
				cleanupDeps(this);
				activeSub = prevEffect;
				shouldTrack = prevShouldTrack;
				this.flags &= -3;
			}
		}
		stop() {
			if (this.flags & 1) {
				for (let link = this.deps; link; link = link.nextDep) removeSub(link);
				this.deps = this.depsTail = void 0;
				cleanupEffect(this);
				this.onStop && this.onStop();
				this.flags &= -2;
			}
		}
		trigger() {
			if (this.flags & 64) pausedQueueEffects.add(this);
			else if (this.scheduler) this.scheduler();
			else this.runIfDirty();
		}
		/**
		* @internal
		*/
		runIfDirty() {
			if (isDirty(this)) this.run();
		}
		get dirty() {
			return isDirty(this);
		}
	};
	var batchDepth = 0;
	var batchedSub;
	var batchedComputed;
	function batch(sub, isComputed = false) {
		sub.flags |= 8;
		if (isComputed) {
			sub.next = batchedComputed;
			batchedComputed = sub;
			return;
		}
		sub.next = batchedSub;
		batchedSub = sub;
	}
	function startBatch() {
		batchDepth++;
	}
	function endBatch() {
		if (--batchDepth > 0) return;
		if (batchedComputed) {
			let e = batchedComputed;
			batchedComputed = void 0;
			while (e) {
				const next = e.next;
				e.next = void 0;
				e.flags &= -9;
				e = next;
			}
		}
		let error;
		while (batchedSub) {
			let e = batchedSub;
			batchedSub = void 0;
			while (e) {
				const next = e.next;
				e.next = void 0;
				e.flags &= -9;
				if (e.flags & 1) try {
					e.trigger();
				} catch (err) {
					if (!error) error = err;
				}
				e = next;
			}
		}
		if (error) throw error;
	}
	function prepareDeps(sub) {
		for (let link = sub.deps; link; link = link.nextDep) {
			link.version = -1;
			link.prevActiveLink = link.dep.activeLink;
			link.dep.activeLink = link;
		}
	}
	function cleanupDeps(sub) {
		let head;
		let tail = sub.depsTail;
		let link = tail;
		while (link) {
			const prev = link.prevDep;
			if (link.version === -1) {
				if (link === tail) tail = prev;
				removeSub(link);
				removeDep(link);
			} else head = link;
			link.dep.activeLink = link.prevActiveLink;
			link.prevActiveLink = void 0;
			link = prev;
		}
		sub.deps = head;
		sub.depsTail = tail;
	}
	function isDirty(sub) {
		for (let link = sub.deps; link; link = link.nextDep) if (link.dep.version !== link.version || link.dep.computed && (refreshComputed(link.dep.computed) || link.dep.version !== link.version)) return true;
		if (sub._dirty) return true;
		return false;
	}
	function refreshComputed(computed) {
		if (computed.flags & 4 && !(computed.flags & 16)) return;
		computed.flags &= -17;
		if (computed.globalVersion === globalVersion) return;
		computed.globalVersion = globalVersion;
		if (!computed.isSSR && computed.flags & 128 && (!computed.deps && !computed._dirty || !isDirty(computed))) return;
		computed.flags |= 2;
		const dep = computed.dep;
		const prevSub = activeSub;
		const prevShouldTrack = shouldTrack;
		activeSub = computed;
		shouldTrack = true;
		try {
			prepareDeps(computed);
			const value = computed.fn(computed._value);
			if (dep.version === 0 || hasChanged(value, computed._value)) {
				computed.flags |= 128;
				computed._value = value;
				dep.version++;
			}
		} catch (err) {
			dep.version++;
			throw err;
		} finally {
			activeSub = prevSub;
			shouldTrack = prevShouldTrack;
			cleanupDeps(computed);
			computed.flags &= -3;
		}
	}
	function removeSub(link, soft = false) {
		const { dep, prevSub, nextSub } = link;
		if (prevSub) {
			prevSub.nextSub = nextSub;
			link.prevSub = void 0;
		}
		if (nextSub) {
			nextSub.prevSub = prevSub;
			link.nextSub = void 0;
		}
		if (dep.subs === link) {
			dep.subs = prevSub;
			if (!prevSub && dep.computed) {
				dep.computed.flags &= -5;
				for (let l = dep.computed.deps; l; l = l.nextDep) removeSub(l, true);
			}
		}
		if (!soft && !--dep.sc && dep.map) dep.map.delete(dep.key);
	}
	function removeDep(link) {
		const { prevDep, nextDep } = link;
		if (prevDep) {
			prevDep.nextDep = nextDep;
			link.prevDep = void 0;
		}
		if (nextDep) {
			nextDep.prevDep = prevDep;
			link.nextDep = void 0;
		}
	}
	var shouldTrack = true;
	var trackStack = [];
	function pauseTracking() {
		trackStack.push(shouldTrack);
		shouldTrack = false;
	}
	function resetTracking() {
		const last = trackStack.pop();
		shouldTrack = last === void 0 ? true : last;
	}
	function cleanupEffect(e) {
		const { cleanup } = e;
		e.cleanup = void 0;
		if (cleanup) {
			const prevSub = activeSub;
			activeSub = void 0;
			try {
				cleanup();
			} finally {
				activeSub = prevSub;
			}
		}
	}
	var globalVersion = 0;
	var Link = class {
		constructor(sub, dep) {
			this.sub = sub;
			this.dep = dep;
			this.version = dep.version;
			this.nextDep = this.prevDep = this.nextSub = this.prevSub = this.prevActiveLink = void 0;
		}
	};
	var Dep = class {
		constructor(computed) {
			this.computed = computed;
			this.version = 0;
			/**
			* Link between this dep and the current active effect
			*/
			this.activeLink = void 0;
			/**
			* Doubly linked list representing the subscribing effects (tail)
			*/
			this.subs = void 0;
			/**
			* For object property deps cleanup
			*/
			this.map = void 0;
			this.key = void 0;
			/**
			* Subscriber counter
			*/
			this.sc = 0;
			/**
			* @internal
			*/
			this.__v_skip = true;
		}
		track(debugInfo) {
			if (!activeSub || !shouldTrack || activeSub === this.computed) return;
			let link = this.activeLink;
			if (link === void 0 || link.sub !== activeSub) {
				link = this.activeLink = new Link(activeSub, this);
				if (!activeSub.deps) activeSub.deps = activeSub.depsTail = link;
				else {
					link.prevDep = activeSub.depsTail;
					activeSub.depsTail.nextDep = link;
					activeSub.depsTail = link;
				}
				addSub(link);
			} else if (link.version === -1) {
				link.version = this.version;
				if (link.nextDep) {
					const next = link.nextDep;
					next.prevDep = link.prevDep;
					if (link.prevDep) link.prevDep.nextDep = next;
					link.prevDep = activeSub.depsTail;
					link.nextDep = void 0;
					activeSub.depsTail.nextDep = link;
					activeSub.depsTail = link;
					if (activeSub.deps === link) activeSub.deps = next;
				}
			}
			return link;
		}
		trigger(debugInfo) {
			this.version++;
			globalVersion++;
			this.notify(debugInfo);
		}
		notify(debugInfo) {
			startBatch();
			try {
				for (let link = this.subs; link; link = link.prevSub) if (link.sub.notify()) link.sub.dep.notify();
			} finally {
				endBatch();
			}
		}
	};
	function addSub(link) {
		link.dep.sc++;
		if (link.sub.flags & 4) {
			const computed = link.dep.computed;
			if (computed && !link.dep.subs) {
				computed.flags |= 20;
				for (let l = computed.deps; l; l = l.nextDep) addSub(l);
			}
			const currentTail = link.dep.subs;
			if (currentTail !== link) {
				link.prevSub = currentTail;
				if (currentTail) currentTail.nextSub = link;
			}
			link.dep.subs = link;
		}
	}
	var targetMap = /* @__PURE__ */ new WeakMap();
	var ITERATE_KEY = /* @__PURE__ */ Symbol("");
	var MAP_KEY_ITERATE_KEY = /* @__PURE__ */ Symbol("");
	var ARRAY_ITERATE_KEY = /* @__PURE__ */ Symbol("");
	function track(target, type, key) {
		if (shouldTrack && activeSub) {
			let depsMap = targetMap.get(target);
			if (!depsMap) targetMap.set(target, depsMap = /* @__PURE__ */ new Map());
			let dep = depsMap.get(key);
			if (!dep) {
				depsMap.set(key, dep = new Dep());
				dep.map = depsMap;
				dep.key = key;
			}
			dep.track();
		}
	}
	function trigger(target, type, key, newValue, oldValue, oldTarget) {
		const depsMap = targetMap.get(target);
		if (!depsMap) {
			globalVersion++;
			return;
		}
		const run = (dep) => {
			if (dep) dep.trigger();
		};
		startBatch();
		if (type === "clear") depsMap.forEach(run);
		else {
			const targetIsArray = isArray(target);
			const isArrayIndex = targetIsArray && isIntegerKey(key);
			if (targetIsArray && key === "length") {
				const newLength = Number(newValue);
				depsMap.forEach((dep, key2) => {
					if (key2 === "length" || key2 === ARRAY_ITERATE_KEY || !isSymbol$1(key2) && key2 >= newLength) run(dep);
				});
			} else {
				if (key !== void 0 || depsMap.has(void 0)) run(depsMap.get(key));
				if (isArrayIndex) run(depsMap.get(ARRAY_ITERATE_KEY));
				switch (type) {
					case "add":
						if (!targetIsArray) {
							run(depsMap.get(ITERATE_KEY));
							if (isMap(target)) run(depsMap.get(MAP_KEY_ITERATE_KEY));
						} else if (isArrayIndex) run(depsMap.get("length"));
						break;
					case "delete":
						if (!targetIsArray) {
							run(depsMap.get(ITERATE_KEY));
							if (isMap(target)) run(depsMap.get(MAP_KEY_ITERATE_KEY));
						}
						break;
					case "set": if (isMap(target)) run(depsMap.get(ITERATE_KEY));
				}
			}
		}
		endBatch();
	}
	function reactiveReadArray(array) {
		const raw = /* @__PURE__ */ toRaw(array);
		if (raw === array) return raw;
		track(raw, "iterate", ARRAY_ITERATE_KEY);
		if (/* @__PURE__ */ isShallow(array)) return raw;
		if (!/* @__PURE__ */ isReadonly(array)) return raw.map(toReactive);
		return /* @__PURE__ */ isReactive(array) ? raw.map((item) => toReadonly(toReactive(item))) : raw.map(toReadonly);
	}
	function shallowReadArray(arr) {
		track(arr = /* @__PURE__ */ toRaw(arr), "iterate", ARRAY_ITERATE_KEY);
		return arr;
	}
	var toReadonlyReactive = (item) => toReadonly(toReactive(item));
	function getWrapper(target) {
		if (/* @__PURE__ */ isReadonly(target)) return /* @__PURE__ */ isReactive(target) ? toReadonlyReactive : toReadonly;
		return toReactive;
	}
	var arrayInstrumentations = {
		__proto__: null,
		[Symbol.iterator]() {
			return iterator(this, Symbol.iterator, getWrapper(this));
		},
		concat(...args) {
			return reactiveReadArray(this).concat(...args.map((x) => isArray(x) ? reactiveReadArray(x) : x));
		},
		entries() {
			const wrap = getWrapper(this);
			return iterator(this, "entries", (value) => {
				value[1] = wrap(value[1]);
				return value;
			});
		},
		every(fn, thisArg) {
			return apply(this, "every", fn, thisArg, void 0, arguments);
		},
		filter(fn, thisArg) {
			return apply(this, "filter", fn, thisArg, (v) => v.map(getWrapper(this)), arguments);
		},
		find(fn, thisArg) {
			return apply(this, "find", fn, thisArg, (item) => getWrapper(this)(item), arguments);
		},
		findIndex(fn, thisArg) {
			return apply(this, "findIndex", fn, thisArg, void 0, arguments);
		},
		findLast(fn, thisArg) {
			return apply(this, "findLast", fn, thisArg, (item) => getWrapper(this)(item), arguments);
		},
		findLastIndex(fn, thisArg) {
			return apply(this, "findLastIndex", fn, thisArg, void 0, arguments);
		},
		forEach(fn, thisArg) {
			return apply(this, "forEach", fn, thisArg, void 0, arguments);
		},
		includes(...args) {
			return searchProxy(this, "includes", args);
		},
		indexOf(...args) {
			return searchProxy(this, "indexOf", args);
		},
		join(separator) {
			return reactiveReadArray(this).join(separator);
		},
		lastIndexOf(...args) {
			return searchProxy(this, "lastIndexOf", args);
		},
		map(fn, thisArg) {
			return apply(this, "map", fn, thisArg, void 0, arguments);
		},
		pop() {
			return noTracking(this, "pop");
		},
		push(...args) {
			return noTracking(this, "push", args);
		},
		reduce(fn, ...args) {
			return reduce(this, "reduce", fn, args);
		},
		reduceRight(fn, ...args) {
			return reduce(this, "reduceRight", fn, args);
		},
		shift() {
			return noTracking(this, "shift");
		},
		some(fn, thisArg) {
			return apply(this, "some", fn, thisArg, void 0, arguments);
		},
		splice(...args) {
			return noTracking(this, "splice", args);
		},
		toReversed() {
			return reactiveReadArray(this).toReversed();
		},
		toSorted(comparer) {
			return reactiveReadArray(this).toSorted(comparer);
		},
		toSpliced(...args) {
			return reactiveReadArray(this).toSpliced(...args);
		},
		unshift(...args) {
			return noTracking(this, "unshift", args);
		},
		values() {
			return iterator(this, "values", getWrapper(this));
		}
	};
	function iterator(self, method, wrapValue) {
		const arr = shallowReadArray(self);
		const methodFn = arr[method];
		const iter = methodFn.call(arr);
		if (arr !== self && !/* @__PURE__ */ isShallow(self)) {
			if (iter[Symbol.toStringTag] === "Array Iterator") {
				const wrapped = Object.create(Object.getPrototypeOf(iter));
				wrapped.next = () => wrapResult(iter.next(), wrapValue);
				if (methodFn !== arrayProto[method]) Object.defineProperties(wrapped, {
					return: { get() {
						const fn = iter.return;
						return typeof fn === "function" ? fn.bind(iter) : fn;
					} },
					throw: { get() {
						const fn = iter.throw;
						return typeof fn === "function" ? fn.bind(iter) : fn;
					} }
				});
				return wrapped;
			}
			iter._next = iter.next;
			iter.next = () => wrapResult(iter._next(), wrapValue);
		}
		return iter;
	}
	function wrapResult(result, wrapValue) {
		if (!result.done) result.value = wrapValue(result.value);
		return result;
	}
	var arrayProto = Array.prototype;
	function apply(self, method, fn, thisArg, wrappedRetFn, args) {
		const arr = shallowReadArray(self);
		const needsWrap = arr !== self && !/* @__PURE__ */ isShallow(self);
		const methodFn = arr[method];
		if (methodFn !== arrayProto[method]) {
			const result2 = methodFn.apply(self, args);
			return needsWrap ? toReactive(result2) : result2;
		}
		let wrappedFn = fn;
		if (arr !== self) {
			if (needsWrap) {
				const wrap = getWrapper(self);
				wrappedFn = function(item, index) {
					return fn.call(this, wrap(item), index, self);
				};
			} else if (fn.length > 2) wrappedFn = function(item, index) {
				return fn.call(this, item, index, self);
			};
		}
		const result = methodFn.call(arr, wrappedFn, thisArg);
		return needsWrap && wrappedRetFn ? wrappedRetFn(result) : result;
	}
	function reduce(self, method, fn, args) {
		const arr = shallowReadArray(self);
		const needsWrap = arr !== self && !/* @__PURE__ */ isShallow(self);
		let wrappedFn = fn;
		let wrapInitialAccumulator = false;
		if (arr !== self) {
			if (needsWrap) {
				const wrap = getWrapper(self);
				wrapInitialAccumulator = args.length === 0;
				wrappedFn = function(acc, item, index) {
					if (wrapInitialAccumulator) {
						wrapInitialAccumulator = false;
						acc = wrap(acc);
					}
					return fn.call(this, acc, wrap(item), index, self);
				};
			} else if (fn.length > 3) wrappedFn = function(acc, item, index) {
				return fn.call(this, acc, item, index, self);
			};
		}
		const result = arr[method](wrappedFn, ...args);
		return wrapInitialAccumulator ? getWrapper(self)(result) : result;
	}
	function searchProxy(self, method, args) {
		const arr = /* @__PURE__ */ toRaw(self);
		track(arr, "iterate", ARRAY_ITERATE_KEY);
		const res = arr[method](...args);
		if ((res === -1 || res === false) && /* @__PURE__ */ isProxy(args[0])) {
			args[0] = /* @__PURE__ */ toRaw(args[0]);
			return arr[method](...args);
		}
		return res;
	}
	function noTracking(self, method, args = []) {
		pauseTracking();
		startBatch();
		const res = (/* @__PURE__ */ toRaw(self))[method].apply(self, args);
		endBatch();
		resetTracking();
		return res;
	}
	var isNonTrackableKeys = /* @__PURE__ */ makeMap(`__proto__,__v_isRef,__isVue`);
	var builtInSymbols = /* @__PURE__ */ new Set(/* @__PURE__ */ Object.getOwnPropertyNames(Symbol).filter((key) => key !== "arguments" && key !== "caller").map((key) => Symbol[key]).filter(isSymbol$1));
	function hasOwnProperty$1(key) {
		if (!isSymbol$1(key)) key = String(key);
		const obj = /* @__PURE__ */ toRaw(this);
		track(obj, "has", key);
		return obj.hasOwnProperty(key);
	}
	var BaseReactiveHandler = class {
		constructor(_isReadonly = false, _isShallow = false) {
			this._isReadonly = _isReadonly;
			this._isShallow = _isShallow;
		}
		get(target, key, receiver) {
			if (key === "__v_skip") return target["__v_skip"];
			const isReadonly2 = this._isReadonly, isShallow2 = this._isShallow;
			if (key === "__v_isReactive") return !isReadonly2;
			else if (key === "__v_isReadonly") return isReadonly2;
			else if (key === "__v_isShallow") return isShallow2;
			else if (key === "__v_raw") {
				if (receiver === (isReadonly2 ? isShallow2 ? shallowReadonlyMap : readonlyMap : isShallow2 ? shallowReactiveMap : reactiveMap).get(target) || Object.getPrototypeOf(target) === Object.getPrototypeOf(receiver)) return target;
				return;
			}
			const targetIsArray = isArray(target);
			if (!isReadonly2) {
				let fn;
				if (targetIsArray && (fn = arrayInstrumentations[key])) return fn;
				if (key === "hasOwnProperty") return hasOwnProperty$1;
			}
			const res = Reflect.get(target, key, /* @__PURE__ */ isRef(target) ? target : receiver);
			if (isSymbol$1(key) ? builtInSymbols.has(key) : isNonTrackableKeys(key)) return res;
			if (!isReadonly2) track(target, "get", key);
			if (isShallow2) return res;
			if (/* @__PURE__ */ isRef(res)) {
				const value = targetIsArray && isIntegerKey(key) ? res : res.value;
				return isReadonly2 && isObject$1(value) ? /* @__PURE__ */ readonly(value) : value;
			}
			if (isObject$1(res)) return isReadonly2 ? /* @__PURE__ */ readonly(res) : /* @__PURE__ */ reactive(res);
			return res;
		}
	};
	var MutableReactiveHandler = class extends BaseReactiveHandler {
		constructor(isShallow2 = false) {
			super(false, isShallow2);
		}
		set(target, key, value, receiver) {
			let oldValue = target[key];
			const isArrayWithIntegerKey = isArray(target) && isIntegerKey(key);
			if (!this._isShallow) {
				const isOldValueReadonly = /* @__PURE__ */ isReadonly(oldValue);
				if (!/* @__PURE__ */ isShallow(value) && !/* @__PURE__ */ isReadonly(value)) {
					oldValue = /* @__PURE__ */ toRaw(oldValue);
					value = /* @__PURE__ */ toRaw(value);
				}
				if (!isArrayWithIntegerKey && /* @__PURE__ */ isRef(oldValue) && !/* @__PURE__ */ isRef(value)) {
					if (isOldValueReadonly) return true;
					else {
						oldValue.value = value;
						return true;
					}
				}
			}
			const hadKey = isArrayWithIntegerKey ? Number(key) < target.length : hasOwn$1(target, key);
			const result = Reflect.set(target, key, value, /* @__PURE__ */ isRef(target) ? target : receiver);
			if (target === /* @__PURE__ */ toRaw(receiver) && result) {
				if (!hadKey) trigger(target, "add", key, value);
				else if (hasChanged(value, oldValue)) trigger(target, "set", key, value, oldValue);
			}
			return result;
		}
		deleteProperty(target, key) {
			const hadKey = hasOwn$1(target, key);
			const oldValue = target[key];
			const result = Reflect.deleteProperty(target, key);
			if (result && hadKey) trigger(target, "delete", key, void 0, oldValue);
			return result;
		}
		has(target, key) {
			const result = Reflect.has(target, key);
			if (!isSymbol$1(key) || !builtInSymbols.has(key)) track(target, "has", key);
			return result;
		}
		ownKeys(target) {
			track(target, "iterate", isArray(target) ? "length" : ITERATE_KEY);
			return Reflect.ownKeys(target);
		}
	};
	var ReadonlyReactiveHandler = class extends BaseReactiveHandler {
		constructor(isShallow2 = false) {
			super(true, isShallow2);
		}
		set(target, key) {
			return true;
		}
		deleteProperty(target, key) {
			return true;
		}
	};
	var mutableHandlers = /* @__PURE__ */ new MutableReactiveHandler();
	var readonlyHandlers = /* @__PURE__ */ new ReadonlyReactiveHandler();
	var shallowReactiveHandlers = /* @__PURE__ */ new MutableReactiveHandler(true);
	var toShallow = (value) => value;
	var getProto = (v) => Reflect.getPrototypeOf(v);
	function createIterableMethod(method, isReadonly2, isShallow2) {
		return function(...args) {
			const target = this["__v_raw"];
			const rawTarget = /* @__PURE__ */ toRaw(target);
			const targetIsMap = isMap(rawTarget);
			const isPair = method === "entries" || method === Symbol.iterator && targetIsMap;
			const isKeyOnly = method === "keys" && targetIsMap;
			const innerIterator = target[method](...args);
			const wrap = isShallow2 ? toShallow : isReadonly2 ? toReadonly : toReactive;
			!isReadonly2 && track(rawTarget, "iterate", isKeyOnly ? MAP_KEY_ITERATE_KEY : ITERATE_KEY);
			return extend(Object.create(innerIterator), { next() {
				const { value, done } = innerIterator.next();
				return done ? {
					value,
					done
				} : {
					value: isPair ? [wrap(value[0]), wrap(value[1])] : wrap(value),
					done
				};
			} });
		};
	}
	function createReadonlyMethod(type) {
		return function(...args) {
			return type === "delete" ? false : type === "clear" ? void 0 : this;
		};
	}
	function createInstrumentations(readonly, shallow) {
		const instrumentations = {
			get(key) {
				const target = this["__v_raw"];
				const rawTarget = /* @__PURE__ */ toRaw(target);
				const rawKey = /* @__PURE__ */ toRaw(key);
				if (!readonly) {
					if (hasChanged(key, rawKey)) track(rawTarget, "get", key);
					track(rawTarget, "get", rawKey);
				}
				const { has } = getProto(rawTarget);
				const wrap = shallow ? toShallow : readonly ? toReadonly : toReactive;
				if (has.call(rawTarget, key)) return wrap(target.get(key));
				else if (has.call(rawTarget, rawKey)) return wrap(target.get(rawKey));
				else if (target !== rawTarget) target.get(key);
			},
			get size() {
				const target = this["__v_raw"];
				!readonly && track(/* @__PURE__ */ toRaw(target), "iterate", ITERATE_KEY);
				return target.size;
			},
			has(key) {
				const target = this["__v_raw"];
				const rawTarget = /* @__PURE__ */ toRaw(target);
				const rawKey = /* @__PURE__ */ toRaw(key);
				if (!readonly) {
					if (hasChanged(key, rawKey)) track(rawTarget, "has", key);
					track(rawTarget, "has", rawKey);
				}
				return key === rawKey ? target.has(key) : target.has(key) || target.has(rawKey);
			},
			forEach(callback, thisArg) {
				const observed = this;
				const target = observed["__v_raw"];
				const rawTarget = /* @__PURE__ */ toRaw(target);
				const wrap = shallow ? toShallow : readonly ? toReadonly : toReactive;
				!readonly && track(rawTarget, "iterate", ITERATE_KEY);
				return target.forEach((value, key) => {
					return callback.call(thisArg, wrap(value), wrap(key), observed);
				});
			}
		};
		extend(instrumentations, readonly ? {
			add: createReadonlyMethod("add"),
			set: createReadonlyMethod("set"),
			delete: createReadonlyMethod("delete"),
			clear: createReadonlyMethod("clear")
		} : {
			add(value) {
				const target = /* @__PURE__ */ toRaw(this);
				const proto = getProto(target);
				const rawValue = /* @__PURE__ */ toRaw(value);
				const valueToAdd = !shallow && !/* @__PURE__ */ isShallow(value) && !/* @__PURE__ */ isReadonly(value) ? rawValue : value;
				if (!(proto.has.call(target, valueToAdd) || hasChanged(value, valueToAdd) && proto.has.call(target, value) || hasChanged(rawValue, valueToAdd) && proto.has.call(target, rawValue))) {
					target.add(valueToAdd);
					trigger(target, "add", valueToAdd, valueToAdd);
				}
				return this;
			},
			set(key, value) {
				if (!shallow && !/* @__PURE__ */ isShallow(value) && !/* @__PURE__ */ isReadonly(value)) value = /* @__PURE__ */ toRaw(value);
				const target = /* @__PURE__ */ toRaw(this);
				const { has, get } = getProto(target);
				let hadKey = has.call(target, key);
				if (!hadKey) {
					key = /* @__PURE__ */ toRaw(key);
					hadKey = has.call(target, key);
				}
				const oldValue = get.call(target, key);
				target.set(key, value);
				if (!hadKey) trigger(target, "add", key, value);
				else if (hasChanged(value, oldValue)) trigger(target, "set", key, value, oldValue);
				return this;
			},
			delete(key) {
				const target = /* @__PURE__ */ toRaw(this);
				const { has, get } = getProto(target);
				let hadKey = has.call(target, key);
				if (!hadKey) {
					key = /* @__PURE__ */ toRaw(key);
					hadKey = has.call(target, key);
				}
				const oldValue = get ? get.call(target, key) : void 0;
				const result = target.delete(key);
				if (hadKey) trigger(target, "delete", key, void 0, oldValue);
				return result;
			},
			clear() {
				const target = /* @__PURE__ */ toRaw(this);
				const hadItems = target.size !== 0;
				const oldTarget = void 0;
				const result = target.clear();
				if (hadItems) trigger(target, "clear", void 0, void 0, oldTarget);
				return result;
			}
		});
		[
			"keys",
			"values",
			"entries",
			Symbol.iterator
		].forEach((method) => {
			instrumentations[method] = createIterableMethod(method, readonly, shallow);
		});
		return instrumentations;
	}
	function createInstrumentationGetter(isReadonly2, shallow) {
		const instrumentations = createInstrumentations(isReadonly2, shallow);
		return (target, key, receiver) => {
			if (key === "__v_isReactive") return !isReadonly2;
			else if (key === "__v_isReadonly") return isReadonly2;
			else if (key === "__v_isShallow") return shallow;
			else if (key === "__v_raw") return target;
			return Reflect.get(hasOwn$1(instrumentations, key) && key in target ? instrumentations : target, key, receiver);
		};
	}
	var mutableCollectionHandlers = { get: /* @__PURE__ */ createInstrumentationGetter(false, false) };
	var shallowCollectionHandlers = { get: /* @__PURE__ */ createInstrumentationGetter(false, true) };
	var readonlyCollectionHandlers = { get: /* @__PURE__ */ createInstrumentationGetter(true, false) };
	var reactiveMap = /* @__PURE__ */ new WeakMap();
	var shallowReactiveMap = /* @__PURE__ */ new WeakMap();
	var readonlyMap = /* @__PURE__ */ new WeakMap();
	var shallowReadonlyMap = /* @__PURE__ */ new WeakMap();
	function targetTypeMap(rawType) {
		switch (rawType) {
			case "Object":
			case "Array": return 1;
			case "Map":
			case "Set":
			case "WeakMap":
			case "WeakSet": return 2;
			default: return 0;
		}
	}
	// @__NO_SIDE_EFFECTS__
	function reactive(target) {
		if (/* @__PURE__ */ isReadonly(target)) return target;
		return createReactiveObject(target, false, mutableHandlers, mutableCollectionHandlers, reactiveMap);
	}
	// @__NO_SIDE_EFFECTS__
	function shallowReactive(target) {
		return createReactiveObject(target, false, shallowReactiveHandlers, shallowCollectionHandlers, shallowReactiveMap);
	}
	// @__NO_SIDE_EFFECTS__
	function readonly(target) {
		return createReactiveObject(target, true, readonlyHandlers, readonlyCollectionHandlers, readonlyMap);
	}
	function createReactiveObject(target, isReadonly2, baseHandlers, collectionHandlers, proxyMap) {
		if (!isObject$1(target)) return target;
		if (target["__v_raw"] && !(isReadonly2 && target["__v_isReactive"])) return target;
		if (target["__v_skip"] || !Object.isExtensible(target)) return target;
		const existingProxy = proxyMap.get(target);
		if (existingProxy) return existingProxy;
		const targetType = targetTypeMap(toRawType(target));
		if (targetType === 0) return target;
		const proxy = new Proxy(target, targetType === 2 ? collectionHandlers : baseHandlers);
		proxyMap.set(target, proxy);
		return proxy;
	}
	// @__NO_SIDE_EFFECTS__
	function isReactive(value) {
		if (/* @__PURE__ */ isReadonly(value)) return /* @__PURE__ */ isReactive(value["__v_raw"]);
		return !!(value && value["__v_isReactive"]);
	}
	// @__NO_SIDE_EFFECTS__
	function isReadonly(value) {
		return !!(value && value["__v_isReadonly"]);
	}
	// @__NO_SIDE_EFFECTS__
	function isShallow(value) {
		return !!(value && value["__v_isShallow"]);
	}
	// @__NO_SIDE_EFFECTS__
	function isProxy(value) {
		return value ? !!value["__v_raw"] : false;
	}
	// @__NO_SIDE_EFFECTS__
	function toRaw(observed) {
		const raw = observed && observed["__v_raw"];
		return raw ? /* @__PURE__ */ toRaw(raw) : observed;
	}
	function markRaw(value) {
		if (!hasOwn$1(value, "__v_skip") && Object.isExtensible(value)) def(value, "__v_skip", true);
		return value;
	}
	var toReactive = (value) => isObject$1(value) ? /* @__PURE__ */ reactive(value) : value;
	var toReadonly = (value) => isObject$1(value) ? /* @__PURE__ */ readonly(value) : value;
	// @__NO_SIDE_EFFECTS__
	function isRef(r) {
		return r ? r["__v_isRef"] === true : false;
	}
	// @__NO_SIDE_EFFECTS__
	function ref(value) {
		return createRef(value, false);
	}
	// @__NO_SIDE_EFFECTS__
	function shallowRef(value) {
		return createRef(value, true);
	}
	function createRef(rawValue, shallow) {
		if (/* @__PURE__ */ isRef(rawValue)) return rawValue;
		return new RefImpl(rawValue, shallow);
	}
	var RefImpl = class {
		constructor(value, isShallow2) {
			this.dep = new Dep();
			this["__v_isRef"] = true;
			this["__v_isShallow"] = false;
			this._rawValue = isShallow2 ? value : /* @__PURE__ */ toRaw(value);
			this._value = isShallow2 ? value : toReactive(value);
			this["__v_isShallow"] = isShallow2;
		}
		get value() {
			this.dep.track();
			return this._value;
		}
		set value(newValue) {
			const oldValue = this._rawValue;
			const useDirectValue = this["__v_isShallow"] || /* @__PURE__ */ isShallow(newValue) || /* @__PURE__ */ isReadonly(newValue);
			newValue = useDirectValue ? newValue : /* @__PURE__ */ toRaw(newValue);
			if (hasChanged(newValue, oldValue)) {
				this._rawValue = newValue;
				this._value = useDirectValue ? newValue : toReactive(newValue);
				this.dep.trigger();
			}
		}
	};
	function unref(ref2) {
		return /* @__PURE__ */ isRef(ref2) ? ref2.value : ref2;
	}
	var shallowUnwrapHandlers = {
		get: (target, key, receiver) => key === "__v_raw" ? target : unref(Reflect.get(target, key, receiver)),
		set: (target, key, value, receiver) => {
			const oldValue = target[key];
			if (/* @__PURE__ */ isRef(oldValue) && !/* @__PURE__ */ isRef(value)) {
				oldValue.value = value;
				return true;
			} else return Reflect.set(target, key, value, receiver);
		}
	};
	function proxyRefs(objectWithRefs) {
		return /* @__PURE__ */ isReactive(objectWithRefs) ? objectWithRefs : new Proxy(objectWithRefs, shallowUnwrapHandlers);
	}
	var ComputedRefImpl = class {
		constructor(fn, setter, isSSR) {
			this.fn = fn;
			this.setter = setter;
			/**
			* @internal
			*/
			this._value = void 0;
			/**
			* @internal
			*/
			this.dep = new Dep(this);
			/**
			* @internal
			*/
			this.__v_isRef = true;
			/**
			* @internal
			*/
			this.deps = void 0;
			/**
			* @internal
			*/
			this.depsTail = void 0;
			/**
			* @internal
			*/
			this.flags = 16;
			/**
			* @internal
			*/
			this.globalVersion = globalVersion - 1;
			/**
			* @internal
			*/
			this.next = void 0;
			this.effect = this;
			this["__v_isReadonly"] = !setter;
			this.isSSR = isSSR;
		}
		/**
		* @internal
		*/
		notify() {
			this.flags |= 16;
			if (!(this.flags & 8) && activeSub !== this) {
				batch(this, true);
				return true;
			}
		}
		get value() {
			const link = this.dep.track();
			refreshComputed(this);
			if (link) link.version = this.dep.version;
			return this._value;
		}
		set value(newValue) {
			if (this.setter) this.setter(newValue);
		}
	};
	// @__NO_SIDE_EFFECTS__
	function computed$1(getterOrOptions, debugOptions, isSSR = false) {
		let getter;
		let setter;
		if (isFunction(getterOrOptions)) getter = getterOrOptions;
		else {
			getter = getterOrOptions.get;
			setter = getterOrOptions.set;
		}
		return new ComputedRefImpl(getter, setter, isSSR);
	}
	var INITIAL_WATCHER_VALUE = {};
	var cleanupMap = /* @__PURE__ */ new WeakMap();
	var activeWatcher = void 0;
	function onWatcherCleanup(cleanupFn, failSilently = false, owner = activeWatcher) {
		if (owner) {
			let cleanups = cleanupMap.get(owner);
			if (!cleanups) cleanupMap.set(owner, cleanups = []);
			cleanups.push(cleanupFn);
		}
	}
	function watch$1(source, cb, options = EMPTY_OBJ) {
		const { immediate, deep, once, scheduler, augmentJob, call, onStop } = options;
		const reactiveGetter = (source2) => {
			if (deep) return source2;
			if (/* @__PURE__ */ isShallow(source2) || deep === false || deep === 0) return traverse(source2, 1);
			return traverse(source2);
		};
		let effect;
		let getter;
		let cleanup;
		let boundCleanup;
		let forceTrigger = false;
		let isMultiSource = false;
		if (/* @__PURE__ */ isRef(source)) {
			getter = () => source.value;
			forceTrigger = /* @__PURE__ */ isShallow(source);
		} else if (/* @__PURE__ */ isReactive(source)) {
			getter = () => reactiveGetter(source);
			forceTrigger = true;
		} else if (isArray(source)) {
			isMultiSource = true;
			forceTrigger = source.some((s) => /* @__PURE__ */ isReactive(s) || /* @__PURE__ */ isShallow(s));
			getter = () => source.map((s) => {
				if (/* @__PURE__ */ isRef(s)) return s.value;
				else if (/* @__PURE__ */ isReactive(s)) return reactiveGetter(s);
				else if (isFunction(s)) return call ? call(s, 2) : s();
			});
		} else if (isFunction(source)) {
			if (cb) getter = call ? () => call(source, 2) : source;
			else getter = () => {
				if (cleanup) {
					pauseTracking();
					try {
						cleanup();
					} finally {
						resetTracking();
					}
				}
				const currentEffect = activeWatcher;
				activeWatcher = effect;
				try {
					return call ? call(source, 3, [boundCleanup]) : source(boundCleanup);
				} finally {
					activeWatcher = currentEffect;
				}
			};
		} else getter = NOOP;
		if (cb && deep) {
			const baseGetter = getter;
			const depth = deep === true ? Infinity : deep;
			getter = () => traverse(baseGetter(), isMultiSource ? depth + 1 : depth);
		}
		const scope = getCurrentScope();
		const watchHandle = () => {
			effect.stop();
			if (scope && scope.active) remove$1(scope.effects, effect);
		};
		let onceCallbackInvoked = false;
		if (once && cb) {
			const _cb = cb;
			cb = (...args) => {
				onceCallbackInvoked = true;
				try {
					return _cb(...args);
				} finally {
					watchHandle();
				}
			};
		}
		let oldValue = isMultiSource ? new Array(source.length).fill(INITIAL_WATCHER_VALUE) : INITIAL_WATCHER_VALUE;
		const job = (immediateFirstRun) => {
			if (onceCallbackInvoked || !(effect.flags & 1) || !effect.dirty && !immediateFirstRun) return;
			if (cb) {
				const newValue = effect.run();
				if (immediateFirstRun || deep || forceTrigger || (isMultiSource ? newValue.some((v, i) => hasChanged(v, oldValue[i])) : hasChanged(newValue, oldValue))) {
					const currentWatcher = activeWatcher;
					pauseTracking();
					try {
						if (cleanup) cleanup();
						activeWatcher = effect;
						const args = [
							newValue,
							oldValue === INITIAL_WATCHER_VALUE ? void 0 : isMultiSource && oldValue[0] === INITIAL_WATCHER_VALUE ? [] : oldValue,
							boundCleanup
						];
						oldValue = newValue;
						call ? call(cb, 3, args) : cb(...args);
					} finally {
						activeWatcher = currentWatcher;
						resetTracking();
					}
				}
			} else effect.run();
		};
		if (augmentJob) augmentJob(job);
		effect = new ReactiveEffect(getter);
		effect.scheduler = scheduler ? () => scheduler(job, false) : job;
		boundCleanup = (fn) => onWatcherCleanup(fn, false, effect);
		cleanup = effect.onStop = () => {
			const cleanups = cleanupMap.get(effect);
			if (cleanups) {
				if (call) call(cleanups, 4);
				else for (const cleanup2 of cleanups) cleanup2();
				cleanupMap.delete(effect);
			}
		};
		if (onStop) effect.onStop = () => {
			cleanup();
			onStop();
		};
		if (cb) {
			if (immediate) job(true);
			else oldValue = effect.run();
		} else if (scheduler) scheduler(job.bind(null, true), true);
		else effect.run();
		watchHandle.pause = effect.pause.bind(effect);
		watchHandle.resume = effect.resume.bind(effect);
		watchHandle.stop = watchHandle;
		return watchHandle;
	}
	function traverse(value, depth = Infinity, seen) {
		if (depth <= 0 || !isObject$1(value) || value["__v_skip"]) return value;
		seen = seen || /* @__PURE__ */ new Map();
		if ((seen.get(value) || 0) >= depth) return value;
		seen.set(value, depth);
		depth--;
		if (/* @__PURE__ */ isRef(value)) traverse(value.value, depth, seen);
		else if (isArray(value)) {
			if (/* @__PURE__ */ isReactive(value) && !/* @__PURE__ */ isReadonly(value) && !/* @__PURE__ */ isShallow(value)) {
				const raw = /* @__PURE__ */ toRaw(value);
				track(raw, "iterate", ARRAY_ITERATE_KEY);
				for (let i = 0; i < raw.length; i++) {
					const item = raw[i];
					traverse(/* @__PURE__ */ isRef(item) ? item : toReactive(item), depth, seen);
				}
			} else for (let i = 0; i < value.length; i++) traverse(value[i], depth, seen);
		} else if (isSet(value) || isMap(value)) value.forEach((v) => {
			traverse(v, depth, seen);
		});
		else if (isPlainObject$3(value)) {
			for (const key in value) traverse(value[key], depth, seen);
			const raw = /* @__PURE__ */ toRaw(value);
			for (const key of Object.getOwnPropertySymbols(raw)) if (Object.prototype.propertyIsEnumerable.call(raw, key)) traverse(value[key], depth, seen);
		}
		return value;
	}
	// node_modules/@vue/runtime-core/dist/runtime-core.esm-bundler.js
	/**
	* @vue/runtime-core v3.5.47
	* (c) 2018-present Yuxi (Evan) You and Vue contributors
	* @license MIT
	**/
	var stack = [];
	function pushWarningContext$1(vnode) {
		stack.push(vnode);
	}
	function popWarningContext$1() {
		stack.pop();
	}
	function callWithErrorHandling(fn, instance, type, args) {
		try {
			return args ? fn(...args) : fn();
		} catch (err) {
			handleError(err, instance, type);
		}
	}
	function callWithAsyncErrorHandling(fn, instance, type, args) {
		if (isFunction(fn)) {
			const res = callWithErrorHandling(fn, instance, type, args);
			if (res && isPromise(res)) res.catch((err) => {
				handleError(err, instance, type, void 0, true);
			});
			return res;
		}
		if (isArray(fn)) {
			const values = [];
			for (let i = 0; i < fn.length; i++) values.push(callWithAsyncErrorHandling(fn[i], instance, type, args));
			return values;
		}
	}
	function handleError(err, instance, type, throwInDev = true, isAsyncError = false) {
		const contextVNode = instance ? instance.vnode : null;
		const { errorHandler, throwUnhandledErrorInProduction } = instance && instance.appContext.config || EMPTY_OBJ;
		if (instance) {
			let cur = instance.parent;
			const exposedInstance = instance.proxy;
			const errorInfo = `https://vuejs.org/error-reference/#runtime-${type}`;
			while (cur) {
				const errorCapturedHooks = cur.ec;
				if (errorCapturedHooks && !cur.isUnmounted && (!isAsyncError || cur.scope.active)) {
					for (let i = 0; i < errorCapturedHooks.length; i++) if (errorCapturedHooks[i](err, exposedInstance, errorInfo) === false) return;
				}
				cur = cur.parent;
			}
			if (errorHandler) {
				pauseTracking();
				callWithErrorHandling(errorHandler, null, 10, [
					err,
					exposedInstance,
					errorInfo
				]);
				resetTracking();
				return;
			}
		}
		logError(err, type, contextVNode, throwInDev, throwUnhandledErrorInProduction);
	}
	function logError(err, type, contextVNode, throwInDev = true, throwInProd = false) {
		if (throwInProd) throw err;
		else console.error(err);
	}
	var queue$1 = [];
	var flushIndex = -1;
	var pendingPostFlushCbs = [];
	var activePostFlushCbs = null;
	var postFlushIndex = 0;
	var resolvedPromise = /* @__PURE__ */ Promise.resolve();
	var currentFlushPromise = null;
	function nextTick(fn) {
		const p = currentFlushPromise || resolvedPromise;
		return fn ? p.then(this ? fn.bind(this) : fn) : p;
	}
	function findInsertionIndex(id) {
		let start = flushIndex + 1;
		let end = queue$1.length;
		while (start < end) {
			const middle = start + end >>> 1;
			const middleJob = queue$1[middle];
			const middleJobId = getId(middleJob);
			if (middleJobId < id || middleJobId === id && middleJob.flags & 2) start = middle + 1;
			else end = middle;
		}
		return start;
	}
	function queueJob(job) {
		if (!(job.flags & 1)) {
			const jobId = getId(job);
			const lastJob = queue$1[queue$1.length - 1];
			if (!lastJob || !(job.flags & 2) && jobId >= getId(lastJob)) queue$1.push(job);
			else queue$1.splice(findInsertionIndex(jobId), 0, job);
			job.flags |= 1;
			queueFlush();
		}
	}
	function queueFlush() {
		if (!currentFlushPromise) currentFlushPromise = resolvedPromise.then(flushJobs);
	}
	function queuePostFlushCb(cb) {
		if (!isArray(cb)) {
			if (activePostFlushCbs && cb.id === -1) activePostFlushCbs.splice(postFlushIndex + 1, 0, cb);
			else if (!(cb.flags & 1)) {
				pendingPostFlushCbs.push(cb);
				cb.flags |= 1;
			}
		} else for (let i = 0; i < cb.length; i++) pendingPostFlushCbs.push(cb[i]);
		queueFlush();
	}
	function flushPreFlushCbs(instance, minUid, seen, i = flushIndex + 1) {
		for (; i < queue$1.length; i++) {
			const cb = queue$1[i];
			if (cb && cb.flags & 2) {
				if (instance && cb.id !== instance.uid || minUid !== void 0 && !(cb.id >= minUid)) continue;
				queue$1.splice(i, 1);
				i = instance ? i - 1 : flushIndex;
				if (cb.flags & 4) cb.flags &= -2;
				cb();
				if (!(cb.flags & 4)) cb.flags &= -2;
			}
		}
	}
	function flushPostFlushCbs(seen, skip, minUid = 0) {
		if (pendingPostFlushCbs.length) {
			let cbs = pendingPostFlushCbs;
			let kept = 0;
			if (skip) {
				cbs = [];
				for (let i = 0; i < pendingPostFlushCbs.length; i++) {
					const cb = pendingPostFlushCbs[i];
					if (cb.i !== void 0 ? !cb.i || cb.i.uid < minUid : skip.has(cb)) pendingPostFlushCbs[kept++] = cb;
					else cbs.push(cb);
				}
			}
			const deduped = [...new Set(cbs)].sort((a, b) => getId(a) - getId(b));
			pendingPostFlushCbs.length = kept;
			if (activePostFlushCbs) {
				for (let i = 0; i < deduped.length; i++) activePostFlushCbs.push(deduped[i]);
				return;
			}
			activePostFlushCbs = deduped;
			for (postFlushIndex = 0; postFlushIndex < activePostFlushCbs.length; postFlushIndex++) {
				const cb = activePostFlushCbs[postFlushIndex];
				if (cb.flags & 4) cb.flags &= -2;
				if (!(cb.flags & 8)) cb();
				cb.flags &= -2;
			}
			activePostFlushCbs = null;
			postFlushIndex = 0;
		}
	}
	var isFlushing = false;
	function flushOnAppMount(fn, minUid) {
		if (isFlushing) {
			fn();
			return;
		}
		const queued = minUid === void 0 ? void 0 : new Set(pendingPostFlushCbs);
		fn();
		isFlushing = true;
		try {
			flushPreFlushCbs(void 0, minUid);
			flushPostFlushCbs(void 0, queued, minUid);
		} finally {
			isFlushing = false;
		}
	}
	var getId = (job) => job.id == null ? job.flags & 2 ? -1 : Infinity : job.id;
	function flushJobs(seen) {
		try {
			for (flushIndex = 0; flushIndex < queue$1.length; flushIndex++) {
				const job = queue$1[flushIndex];
				if (job && !(job.flags & 8)) {
					if (job.flags & 4) job.flags &= -2;
					callWithErrorHandling(job, job.i, job.i ? 15 : 14);
					if (!(job.flags & 4)) job.flags &= -2;
				}
			}
		} finally {
			for (; flushIndex < queue$1.length; flushIndex++) {
				const job = queue$1[flushIndex];
				if (job) job.flags &= -2;
			}
			flushIndex = -1;
			queue$1.length = 0;
			flushPostFlushCbs(seen);
			currentFlushPromise = null;
			if (queue$1.length || pendingPostFlushCbs.length) flushJobs(seen);
		}
	}
	var currentRenderingInstance = null;
	var currentScopeId = null;
	function setCurrentRenderingInstance$1(instance) {
		const prev = currentRenderingInstance;
		currentRenderingInstance = instance;
		currentScopeId = instance && instance.type.__scopeId || null;
		return prev;
	}
	function withCtx(fn, ctx = currentRenderingInstance, isNonScopedSlot) {
		if (!ctx) return fn;
		if (fn._n) return fn;
		const renderFnWithContext = (...args) => {
			if (renderFnWithContext._d) setBlockTracking(-1);
			const prevInstance = setCurrentRenderingInstance$1(ctx);
			const prevStackSize = blockStack.length;
			let res;
			try {
				res = fn(...args);
			} finally {
				for (let i = blockStack.length; i > prevStackSize; i--) closeBlock();
				setCurrentRenderingInstance$1(prevInstance);
				if (renderFnWithContext._d) setBlockTracking(1);
			}
			return res;
		};
		renderFnWithContext._n = true;
		renderFnWithContext._c = true;
		renderFnWithContext._d = true;
		return renderFnWithContext;
	}
	function invokeDirectiveHook(vnode, prevVNode, instance, name) {
		let hookVNode = vnode;
		if (name === "beforeMount") vnode._mount = vnode;
		else if (name === "beforeUpdate") {
			const mount = prevVNode && prevVNode._mount;
			if (mount) {
				mount._latest = vnode;
				vnode._mount = mount;
			}
		} else if (name === "mounted") {
			const latest = vnode._latest;
			vnode._mount = vnode._latest = void 0;
			if (latest) {
				hookVNode = latest;
				latest._mount = void 0;
			}
		}
		const bindings = hookVNode.dirs;
		const oldBindings = prevVNode && prevVNode.dirs;
		for (let i = 0; i < bindings.length; i++) {
			let binding = bindings[i];
			if (oldBindings) binding.oldValue = oldBindings[i].value;
			else if (name === "mounted" && binding.oldValue !== void 0) binding = extend({}, binding, { oldValue: void 0 });
			let hook = binding.dir[name];
			if (hook) {
				pauseTracking();
				callWithAsyncErrorHandling(hook, instance, 8, [
					vnode.el,
					binding,
					hookVNode,
					prevVNode
				]);
				resetTracking();
			}
		}
	}
	function provide(key, value) {
		if (currentInstance) {
			let provides = currentInstance.provides;
			const parentProvides = currentInstance.parent && currentInstance.parent.provides;
			if (parentProvides === provides) provides = currentInstance.provides = Object.create(parentProvides);
			provides[key] = value;
		}
	}
	function inject(key, defaultValue, treatDefaultAsFactory = false) {
		const instance = getCurrentInstance();
		if (instance || currentApp) {
			let provides = currentApp ? currentApp._context.provides : instance ? instance.parent == null || instance.ce ? instance.vnode.appContext && instance.vnode.appContext.provides : instance.parent.provides : void 0;
			if (provides && key in provides) return provides[key];
			else if (arguments.length > 1) return treatDefaultAsFactory && isFunction(defaultValue) ? defaultValue.call(instance && instance.proxy) : defaultValue;
		}
	}
	var ssrContextKey = /* @__PURE__ */ Symbol.for("v-scx");
	var useSSRContext = () => {
		{
			const ctx = inject(ssrContextKey);
			if (!ctx) {}
			return ctx;
		}
	};
	function watch(source, cb, options) {
		return doWatch(source, cb, options);
	}
	function doWatch(source, cb, options = EMPTY_OBJ) {
		const { immediate, deep, flush, once } = options;
		const baseWatchOptions = extend({}, options);
		const runsImmediately = cb && immediate || !cb && flush !== "post";
		let ssrCleanup;
		if (isInSSRComponentSetup) {
			if (flush === "sync") {
				const ctx = useSSRContext();
				ssrCleanup = ctx.__watcherHandles || (ctx.__watcherHandles = []);
			} else if (!runsImmediately) {
				const watchStopHandle = () => {};
				watchStopHandle.stop = NOOP;
				watchStopHandle.resume = NOOP;
				watchStopHandle.pause = NOOP;
				return watchStopHandle;
			}
		}
		let instance = currentInstance;
		let watcherJob;
		if (instance && getCurrentScope() !== instance.scope) {
			if (instance.scope.active) {
				const ownerScope = instance.scope.run(() => new EffectScope());
				ownerScope.run(() => onScopeDispose(() => Promise.resolve().then(() => {
					instance = null;
					if (watcherJob) watcherJob.i = null;
				})));
				baseWatchOptions.onStop = () => ownerScope.stop();
			} else instance = null;
		}
		baseWatchOptions.call = (fn, type, args) => callWithAsyncErrorHandling(fn, instance, type, args);
		let isPre = false;
		if (flush === "post") baseWatchOptions.scheduler = (job) => {
			job.i = instance;
			queuePostRenderEffect(job, instance && instance.suspense);
		};
		else if (flush !== "sync") {
			isPre = true;
			baseWatchOptions.scheduler = (job, isFirstRun) => {
				if (isFirstRun) job();
				else queueJob(job);
			};
		}
		baseWatchOptions.augmentJob = (job) => {
			watcherJob = job;
			if (cb) job.flags |= 4;
			if (isPre) {
				job.flags |= 2;
				if (instance) {
					job.id = instance.uid;
					job.i = instance;
				}
			}
		};
		const watchHandle = watch$1(source, cb, baseWatchOptions);
		if (isInSSRComponentSetup) {
			if (ssrCleanup) ssrCleanup.push(watchHandle);
			else if (runsImmediately) watchHandle();
		}
		return watchHandle;
	}
	function instanceWatch(source, value, options) {
		const publicThis = this.proxy;
		const getter = isString(source) ? source.includes(".") ? createPathGetter(publicThis, source) : () => publicThis[source] : source.bind(publicThis, publicThis);
		let cb;
		if (isFunction(value)) cb = value;
		else {
			cb = value.handler;
			options = value;
		}
		const reset = setCurrentInstance(this);
		const res = doWatch(getter, cb.bind(publicThis), options);
		reset();
		return res;
	}
	function createPathGetter(ctx, path) {
		const segments = path.split(".");
		return () => {
			let cur = ctx;
			for (let i = 0; i < segments.length && cur; i++) cur = cur[segments[i]];
			return cur;
		};
	}
	var TeleportEndKey = /* @__PURE__ */ Symbol("_vte");
	var isTeleport = (type) => type.__isTeleport;
	var leaveCbKey = /* @__PURE__ */ Symbol("_leaveCb");
	function findNonCommentChild(children) {
		let child = children[0];
		if (children.length > 1) {
			for (const c of children) if (c.type !== Comment) {
				child = c;
				break;
			}
		}
		return child;
	}
	function getInnerChild$1(vnode) {
		if (!isKeepAlive(vnode)) {
			if (isTeleport(vnode.type) && vnode.children) return findNonCommentChild(vnode.children);
			return vnode;
		}
		if (vnode.component) return vnode.component.subTree;
		const { shapeFlag, children } = vnode;
		if (children) {
			if (shapeFlag & 16) return children[0];
			if (shapeFlag & 32 && isFunction(children.default)) return children.default();
		}
	}
	function setTransitionHooks(vnode, hooks) {
		if (vnode.shapeFlag & 6 && vnode.component) {
			vnode.transition = hooks;
			const subTree = vnode.component.subTree;
			setTransitionHooks(isTeleport(subTree.type) ? getInnerChild$1(subTree) || subTree : subTree, hooks);
		} else if (vnode.shapeFlag & 128) {
			const suspense = vnode.suspense;
			if (suspense) {
				const branch = suspense.isHydrating ? suspense.pendingBranch : suspense.activeBranch;
				if (branch) setTransitionHooks(branch, hooks.clone(branch));
			} else {
				vnode.ssContent.transition = hooks.clone(vnode.ssContent);
				vnode.ssFallback.transition = hooks.clone(vnode.ssFallback);
			}
		} else {
			vnode.transition = hooks;
			if (vnode.type === Fragment && isArray(vnode.children)) {
				const child = filterSingleRoot(vnode.children, false);
				if (child) setTransitionHooks(child, hooks);
			}
		}
	}
	function getTransitionRoot(vnode) {
		if (vnode.component) return getTransitionRoot(vnode.component.subTree);
		if (vnode.type === Fragment) {
			const child = isArray(vnode.children) && filterSingleRoot(vnode.children, false);
			return child ? getTransitionRoot(child) : void 0;
		}
		if (vnode.type !== Comment) return vnode;
	}
	// @__NO_SIDE_EFFECTS__
	function defineComponent(options, extraOptions) {
		return isFunction(options) ? /* @__PURE__ */ (() => extend({ name: options.name }, extraOptions, { setup: options }))() : options;
	}
	function markAsyncBoundary(instance) {
		instance.ids = [
			instance.ids[0] + instance.ids[2]++ + "-",
			0,
			0
		];
	}
	function isTemplateRefKey(refs, key) {
		let desc;
		return !!((desc = Object.getOwnPropertyDescriptor(refs, key)) && !desc.configurable);
	}
	var pendingSetRefMap = /* @__PURE__ */ new WeakMap();
	function setRef(rawRef, oldRawRef, parentSuspense, vnode, isUnmount = false) {
		if (isArray(rawRef)) {
			rawRef.forEach((r, i) => setRef(r, oldRawRef && (isArray(oldRawRef) ? oldRawRef[i] : oldRawRef), parentSuspense, vnode, isUnmount));
			return;
		}
		if (isAsyncWrapper(vnode) && !isUnmount) {
			if (vnode.shapeFlag & 512 && vnode.type.__asyncResolved && vnode.component.subTree.component) setRef(rawRef, oldRawRef, parentSuspense, vnode.component.subTree);
			return;
		}
		const refValue = vnode.shapeFlag & 4 ? getComponentPublicInstance(vnode.component) : vnode.el;
		const value = isUnmount ? null : refValue;
		const { i: owner, r: ref } = rawRef;
		const oldRef = oldRawRef && oldRawRef.r;
		const refs = owner.refs === EMPTY_OBJ ? owner.refs = {} : owner.refs;
		const setupState = owner.setupState;
		const rawSetupState = /* @__PURE__ */ toRaw(setupState);
		const canSetSetupRef = setupState === EMPTY_OBJ ? NO : (key) => {
			if (isTemplateRefKey(refs, key)) return false;
			return hasOwn$1(rawSetupState, key);
		};
		const canSetRef = (ref2, key) => {
			if (key && isTemplateRefKey(refs, key)) return false;
			return true;
		};
		if (oldRef != null && oldRef !== ref) {
			invalidatePendingSetRef(oldRawRef);
			if (isString(oldRef)) {
				refs[oldRef] = null;
				if (canSetSetupRef(oldRef)) setupState[oldRef] = null;
			} else if (/* @__PURE__ */ isRef(oldRef)) {
				const oldRawRefAtom = oldRawRef;
				if (canSetRef(oldRef, oldRawRefAtom.k)) oldRef.value = null;
				if (oldRawRefAtom.k) refs[oldRawRefAtom.k] = null;
			}
		}
		if (isFunction(ref)) callWithErrorHandling(ref, owner, 12, [value, refs]);
		else {
			const _isString = isString(ref);
			const _isRef = /* @__PURE__ */ isRef(ref);
			if (_isString || _isRef) {
				const doSet = () => {
					if (rawRef.f) {
						const existing = _isString ? canSetSetupRef(ref) ? setupState[ref] : refs[ref] : canSetRef(ref) || !rawRef.k ? ref.value : refs[rawRef.k];
						if (isUnmount) isArray(existing) && remove$1(existing, refValue);
						else if (!isArray(existing)) {
							if (_isString) {
								refs[ref] = [refValue];
								if (canSetSetupRef(ref)) setupState[ref] = refs[ref];
							} else {
								const newVal = [refValue];
								if (canSetRef(ref, rawRef.k)) ref.value = newVal;
								if (rawRef.k) refs[rawRef.k] = newVal;
							}
						} else if (!existing.includes(refValue)) existing.push(refValue);
					} else if (_isString) {
						refs[ref] = value;
						if (canSetSetupRef(ref)) setupState[ref] = value;
					} else if (_isRef) {
						if (canSetRef(ref, rawRef.k)) ref.value = value;
						if (rawRef.k) refs[rawRef.k] = value;
					}
				};
				if (value) {
					const job = () => {
						doSet();
						pendingSetRefMap.delete(rawRef);
					};
					job.id = -1;
					pendingSetRefMap.set(rawRef, job);
					queuePostRenderEffect(job, parentSuspense);
				} else {
					invalidatePendingSetRef(rawRef);
					doSet();
				}
			}
		}
	}
	function invalidatePendingSetRef(rawRef) {
		const pendingSetRef = pendingSetRefMap.get(rawRef);
		if (pendingSetRef) {
			pendingSetRef.flags |= 8;
			pendingSetRefMap.delete(rawRef);
		}
	}
	var hasLoggedMismatchError = false;
	var logMismatchError = () => {
		if (hasLoggedMismatchError) return;
		console.error("Hydration completed but contains mismatches.");
		hasLoggedMismatchError = true;
	};
	var isSVGContainer = (container) => container.namespaceURI.includes("svg") && container.tagName !== "foreignObject";
	var isMathMLContainer = (container) => container.namespaceURI.includes("MathML");
	var getContainerType = (container) => {
		if (container.nodeType !== 1) return void 0;
		if (isSVGContainer(container)) return "svg";
		if (isMathMLContainer(container)) return "mathml";
	};
	var isComment$1 = (node) => node.nodeType === 8;
	function createHydrationFunctions(rendererInternals) {
		const { mt: mountComponent, p: patch, o: { patchProp, createText, nextSibling, parentNode, remove, insert, createComment } } = rendererInternals;
		const hydrate = (vnode, container) => {
			if (!container.hasChildNodes()) {
				patch(null, vnode, container);
				flushPostFlushCbs();
				container._vnode = vnode;
				return;
			}
			hydrateNode(container.firstChild, vnode, null, null, null);
			flushPostFlushCbs();
			container._vnode = vnode;
		};
		const hydrateNode = (node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized = false) => {
			optimized = optimized || !!vnode.dynamicChildren;
			const isFragmentStart = isComment$1(node) && node.data === "[";
			const onMismatch = () => handleMismatch(node, vnode, parentComponent, parentSuspense, slotScopeIds, isFragmentStart);
			const { type, ref, shapeFlag, patchFlag } = vnode;
			let domType = node.nodeType;
			vnode.el = node;
			if (patchFlag === -2) {
				optimized = false;
				vnode.dynamicChildren = null;
			}
			let nextNode = null;
			switch (type) {
				case Text:
					if (domType !== 3) {
						if (vnode.children === "") {
							insert(vnode.el = createText(""), parentNode(node), node);
							nextNode = node;
						} else nextNode = onMismatch();
					} else {
						if (node.data !== vnode.children) {
							logMismatchError();
							node.data = vnode.children;
						}
						nextNode = nextSibling(node);
					}
					break;
				case Comment:
					if (isTemplateNode(node)) {
						nextNode = nextSibling(node);
						replaceNode(vnode.el = node.content.firstChild, node, parentComponent);
					} else if (domType !== 8 || isFragmentStart) nextNode = onMismatch();
					else nextNode = nextSibling(node);
					break;
				case Static:
					if (isFragmentStart) {
						node = nextSibling(node);
						domType = node.nodeType;
					}
					if (domType === 1 || domType === 3) {
						nextNode = node;
						const needToAdoptContent = !vnode.children.length;
						for (let i = 0; i < vnode.staticCount; i++) {
							if (needToAdoptContent) vnode.children += nextNode.nodeType === 1 ? nextNode.outerHTML : nextNode.data;
							if (i === vnode.staticCount - 1) vnode.anchor = nextNode;
							nextNode = nextSibling(nextNode);
						}
						return isFragmentStart ? nextSibling(nextNode) : nextNode;
					} else nextNode = onMismatch();
					break;
				case Fragment:
					if (!isFragmentStart) nextNode = onMismatch();
					else nextNode = hydrateFragment(node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized);
					break;
				default: if (shapeFlag & 1) {
					if ((domType !== 1 || vnode.type.toLowerCase() !== node.tagName.toLowerCase()) && !isTemplateNode(node)) nextNode = onMismatch();
					else nextNode = hydrateElement(node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized);
				} else if (shapeFlag & 6) {
					vnode.slotScopeIds = slotScopeIds;
					const container = parentNode(node);
					if (isFragmentStart) nextNode = locateClosingAnchor(node);
					else if (isComment$1(node) && node.data === "teleport start") nextNode = locateClosingAnchor(node, node.data, "teleport end");
					else nextNode = nextSibling(node);
					mountComponent(vnode, container, null, parentComponent, parentSuspense, getContainerType(container), optimized);
					if ((isAsyncWrapper(vnode) || vnode.component.asyncDep) && !vnode.component.subTree) {
						let subTree;
						if (isFragmentStart) {
							subTree = createVNode(Static);
							subTree.anchor = nextNode ? nextNode.previousSibling : container.lastChild;
						} else subTree = node.nodeType === 3 ? createTextVNode("") : createVNode(node.nodeType === 8 ? Comment : "div");
						subTree.el = node;
						vnode.component.subTree = subTree;
					}
				} else if (shapeFlag & 64) {
					if (domType !== 8) nextNode = onMismatch();
					else nextNode = vnode.type.hydrate(node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized, rendererInternals, hydrateChildren);
				} else if (shapeFlag & 128) nextNode = vnode.type.hydrate(node, vnode, parentComponent, parentSuspense, getContainerType(parentNode(node)), slotScopeIds, optimized, rendererInternals, hydrateNode);
			}
			if (ref != null) setRef(ref, null, parentSuspense, vnode);
			return nextNode;
		};
		const hydrateElement = (el, vnode, parentComponent, parentSuspense, slotScopeIds, optimized) => {
			optimized = optimized || !!vnode.dynamicChildren;
			const { type, dynamicProps, props, patchFlag, shapeFlag, dirs, transition } = vnode;
			const forcePatch = type === "input" || type === "option";
			const hasDynamicProps = !!dynamicProps;
			if (forcePatch || hasDynamicProps || patchFlag !== -1 || transition && type !== "template" && isTemplateNode(el)) {
				if (dirs) invokeDirectiveHook(vnode, null, parentComponent, "created");
				let needCallTransitionHooks = false;
				if (isTemplateNode(el)) {
					needCallTransitionHooks = needTransition(null, transition) && parentComponent && parentComponent.vnode.props && parentComponent.vnode.props.appear;
					const content = el.content.firstChild;
					if (needCallTransitionHooks) {
						const cls = content.getAttribute("class");
						if (cls) content.$cls = cls;
						transition.beforeEnter(content);
					}
					replaceNode(content, el, parentComponent);
					vnode.el = el = content;
				}
				if (shapeFlag & 16 && !(props && (props.innerHTML || props.textContent))) {
					let next = hydrateChildren(el.firstChild, vnode, el, parentComponent, parentSuspense, slotScopeIds, optimized);
					if (next && !isMismatchAllowed(el, 1)) logMismatchError();
					while (next) {
						const cur = next;
						next = next.nextSibling;
						remove(cur);
					}
				} else if (shapeFlag & 8) {
					let clientText = vnode.children;
					if (clientText[0] === "\n" && (el.tagName === "PRE" || el.tagName === "TEXTAREA")) clientText = clientText.slice(1);
					const { textContent } = el;
					if (textContent !== clientText && textContent !== clientText.replace(/\r\n|\r/g, "\n")) {
						if (!isMismatchAllowed(el, 0)) logMismatchError();
						el.textContent = vnode.children;
					}
				}
				if (props) {
					if (forcePatch || hasDynamicProps || !optimized || patchFlag & 48) {
						const isCustomElement = el.tagName.includes("-");
						const namespace = el.namespaceURI.includes("svg") ? "svg" : el.namespaceURI.includes("MathML") ? "mathml" : void 0;
						for (const key in props) if (forcePatch && (key.endsWith("value") || key === "indeterminate") || isOn(key) && !isReservedProp(key) || key[0] === "." || isCustomElement && !isReservedProp(key) || dynamicProps && dynamicProps.includes(key)) {
							if (isUnchangedResourceProp(el, key, props[key])) continue;
							patchProp(el, key, null, props[key], namespace, parentComponent);
						}
					} else if (props.onClick) patchProp(el, "onClick", null, props.onClick, void 0, parentComponent);
					else if (patchFlag & 4 && /* @__PURE__ */ isReactive(props.style)) for (const key in props.style) props.style[key];
				}
				let vnodeHooks;
				if (vnodeHooks = props && props.onVnodeBeforeMount) invokeVNodeHook(vnodeHooks, parentComponent, vnode);
				if (dirs) invokeDirectiveHook(vnode, null, parentComponent, "beforeMount");
				if ((vnodeHooks = props && props.onVnodeMounted) || dirs || needCallTransitionHooks) queueEffectWithSuspense(() => {
					vnodeHooks && invokeVNodeHook(vnodeHooks, parentComponent, vnode);
					needCallTransitionHooks && transition.enter(el);
					dirs && invokeDirectiveHook(vnode, null, parentComponent, "mounted");
				}, parentSuspense);
			}
			return el.nextSibling;
		};
		const hydrateChildren = (node, parentVNode, container, parentComponent, parentSuspense, slotScopeIds, optimized, anchor) => {
			optimized = optimized || !!parentVNode.dynamicChildren;
			const children = parentVNode.children;
			const l = children.length;
			const isFragment = parentVNode.type === Fragment;
			let hasCheckedMismatch = false;
			for (let i = 0; i < l; i++) {
				const vnode = optimized ? children[i] : children[i] = normalizeVNode$1(children[i]);
				const isText = vnode.type === Text;
				if (isFragment && node && isComment$1(node) && node.data === "]") anchor = node;
				if (node && node !== anchor) {
					if (isText && !optimized) {
						if (i + 1 < l && normalizeVNode$1(children[i + 1]).type === Text) {
							insert(createText(node.data.slice(vnode.children.length)), container, nextSibling(node));
							node.data = vnode.children;
						}
					}
					node = hydrateNode(node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized);
				} else if (isText && !vnode.children) insert(vnode.el = createText(""), container, anchor);
				else {
					if (!hasCheckedMismatch) {
						hasCheckedMismatch = true;
						if (!isMismatchAllowed(container, 1)) logMismatchError();
					}
					patch(null, vnode, container, anchor, parentComponent, parentSuspense, getContainerType(container), slotScopeIds);
				}
			}
			return node;
		};
		const hydrateFragment = (node, vnode, parentComponent, parentSuspense, slotScopeIds, optimized) => {
			const { slotScopeIds: fragmentSlotScopeIds } = vnode;
			if (fragmentSlotScopeIds) slotScopeIds = slotScopeIds ? slotScopeIds.concat(fragmentSlotScopeIds) : fragmentSlotScopeIds;
			const container = parentNode(node);
			const next = hydrateChildren(nextSibling(node), vnode, container, parentComponent, parentSuspense, slotScopeIds, optimized);
			if (next && isComment$1(next) && next.data === "]") return nextSibling(vnode.anchor = next);
			else {
				logMismatchError();
				insert(vnode.anchor = createComment(`]`), container, next);
				return next;
			}
		};
		const handleMismatch = (node, vnode, parentComponent, parentSuspense, slotScopeIds, isFragment) => {
			if (!isNodeMismatchAllowed(node, vnode)) logMismatchError();
			vnode.el = null;
			if (isFragment) {
				const end = locateClosingAnchor(node);
				while (true) {
					const next2 = nextSibling(node);
					if (next2 && next2 !== end) remove(next2);
					else break;
				}
			}
			const next = nextSibling(node);
			const container = parentNode(node);
			remove(node);
			patch(null, vnode, container, next, parentComponent, parentSuspense, getContainerType(container), slotScopeIds);
			if (parentComponent && parentComponent.vnode.el === node) {
				parentComponent.vnode.el = vnode.el;
				updateHOCHostEl(parentComponent, vnode.el);
			}
			return next;
		};
		const locateClosingAnchor = (node, open = "[", close = "]") => {
			let match = 0;
			while (node) {
				node = nextSibling(node);
				if (node && isComment$1(node)) {
					if (node.data === open) match++;
					if (node.data === close) {
						if (match === 0) return nextSibling(node);
						else match--;
					}
				}
			}
			return node;
		};
		const replaceNode = (newNode, oldNode, parentComponent) => {
			const parentNode2 = oldNode.parentNode;
			if (parentNode2) parentNode2.replaceChild(newNode, oldNode);
			let parent = parentComponent;
			while (parent) {
				if (parent.vnode.el === oldNode) parent.vnode.el = parent.subTree.el = newNode;
				parent = parent.parent;
			}
		};
		const isTemplateNode = (node) => {
			return node.nodeType === 1 && node.tagName === "TEMPLATE";
		};
		return [hydrate, hydrateNode];
	}
	var resourceProps = /* @__PURE__ */ new Set([
		"src",
		"srcset",
		"href",
		"poster"
	]);
	function isUnchangedResourceProp(el, key, clientValue) {
		if (!resourceProps.has(key)) return false;
		return el.getAttribute(key) === (clientValue == null ? null : `${clientValue}`);
	}
	var allowMismatchAttr = "data-allow-mismatch";
	var MismatchTypeString = {
		[0]: "text",
		[1]: "children",
		[2]: "class",
		[3]: "style",
		[4]: "attribute"
	};
	function isMismatchAllowed(el, allowedType) {
		if (allowedType === 0 || allowedType === 1) while (el && !el.hasAttribute(allowMismatchAttr)) el = el.parentElement;
		return isMismatchAllowedByAttr(el && el.getAttribute(allowMismatchAttr), allowedType);
	}
	function isMismatchAllowedByAttr(allowedAttr, allowedType) {
		if (allowedAttr == null) return false;
		else if (allowedAttr === "") return true;
		else {
			const list = allowedAttr.split(",");
			if (allowedType === 0 && list.includes("children")) return true;
			return list.includes(MismatchTypeString[allowedType]);
		}
	}
	function isNodeMismatchAllowed(node, vnode) {
		return isMismatchAllowed(node.parentElement, 1) || isMismatchAllowedByNode(node) || isMismatchAllowedByVNode(vnode);
	}
	function isMismatchAllowedByNode(node) {
		return node.nodeType === 1 && isMismatchAllowedByAttr(node.getAttribute(allowMismatchAttr), 1);
	}
	function isMismatchAllowedByVNode({ props }) {
		const allowedAttr = props && props[allowMismatchAttr];
		return typeof allowedAttr === "string" && isMismatchAllowedByAttr(allowedAttr, 1);
	}
	getGlobalThis().requestIdleCallback;
	getGlobalThis().cancelIdleCallback;
	var isAsyncWrapper = (i) => !!i.type.__asyncLoader;
	var isKeepAlive = (vnode) => vnode.type.__isKeepAlive;
	function onActivated(hook, target) {
		registerKeepAliveHook(hook, "a", target);
	}
	function onDeactivated(hook, target) {
		registerKeepAliveHook(hook, "da", target);
	}
	function registerKeepAliveHook(hook, type, target = currentInstance) {
		const wrappedHook = hook.__wdc || (hook.__wdc = () => {
			let current = target;
			while (current) {
				if (current.isDeactivated) return;
				current = current.parent;
			}
			return hook();
		});
		injectHook(type, wrappedHook, target);
		if (target) {
			let current = target.parent;
			while (current && current.parent) {
				if (isKeepAlive(current.parent.vnode)) injectToKeepAliveRoot(wrappedHook, type, target, current);
				current = current.parent;
			}
		}
	}
	function injectToKeepAliveRoot(hook, type, target, keepAliveRoot) {
		const injected = injectHook(type, hook, keepAliveRoot, true);
		const removal = injectHook("um", () => remove$1(keepAliveRoot[type], injected), target);
		removal.flags = 16;
	}
	function injectHook(type, hook, target = currentInstance, prepend = false) {
		if (target) {
			const hooks = target[type] || (target[type] = []);
			const wrappedHook = hook.__weh || (hook.__weh = (...args) => {
				pauseTracking();
				const reset = setCurrentInstance(target);
				const res = callWithAsyncErrorHandling(hook, target, type, args);
				reset();
				resetTracking();
				return res;
			});
			if (prepend) hooks.unshift(wrappedHook);
			else hooks.push(wrappedHook);
			return wrappedHook;
		}
	}
	var createHook = (lifecycle) => (hook, target = currentInstance) => {
		if (!isInSSRComponentSetup || lifecycle === "sp") injectHook(lifecycle, (...args) => hook(...args), target);
	};
	var onBeforeMount = createHook("bm");
	var onMounted = createHook("m");
	var onBeforeUpdate = createHook("bu");
	var onUpdated = createHook("u");
	var onBeforeUnmount = createHook("bum");
	var onUnmounted = createHook("um");
	var onServerPrefetch = createHook("sp");
	var onRenderTriggered = createHook("rtg");
	var onRenderTracked = createHook("rtc");
	function onErrorCaptured(hook, target = currentInstance) {
		injectHook("ec", hook, target);
	}
	var NULL_DYNAMIC_COMPONENT = /* @__PURE__ */ Symbol.for("v-ndc");
	function renderList(source, renderItem, cache, index) {
		let ret;
		const cached = cache && cache[index];
		const sourceIsArray = isArray(source);
		if (sourceIsArray || isString(source)) {
			const sourceIsReactiveArray = sourceIsArray && /* @__PURE__ */ isReactive(source);
			let needsWrap = false;
			let isReadonlySource = false;
			if (sourceIsReactiveArray) {
				needsWrap = !/* @__PURE__ */ isShallow(source);
				isReadonlySource = /* @__PURE__ */ isReadonly(source);
				source = shallowReadArray(source);
			}
			ret = new Array(source.length);
			for (let i = 0, l = source.length; i < l; i++) ret[i] = renderItem(needsWrap ? isReadonlySource ? toReadonly(toReactive(source[i])) : toReactive(source[i]) : source[i], i, void 0, cached && cached[i]);
		} else if (typeof source === "number") {
			if (!Number.isInteger(source) || source < 0) ret = [];
			else {
				ret = new Array(source);
				for (let i = 0; i < source; i++) ret[i] = renderItem(i + 1, i, void 0, cached && cached[i]);
			}
		} else if (isObject$1(source)) {
			if (source[Symbol.iterator]) ret = Array.from(source, (item, i) => renderItem(item, i, void 0, cached && cached[i]));
			else {
				const keys = Object.keys(source);
				ret = new Array(keys.length);
				for (let i = 0, l = keys.length; i < l; i++) {
					const key = keys[i];
					ret[i] = renderItem(source[key], key, i, cached && cached[i]);
				}
			}
		} else ret = [];
		if (cache) cache[index] = ret;
		return ret;
	}
	function ensureValidVNode$1(vnodes) {
		return vnodes.some((child) => {
			if (!isVNode$2(child)) return true;
			if (child.type === Comment) return false;
			if (child.type === Fragment && !ensureValidVNode$1(child.children)) return false;
			return true;
		}) ? vnodes : null;
	}
	var getPublicInstance = (i) => {
		if (!i) return null;
		if (isStatefulComponent(i)) return getComponentPublicInstance(i);
		return getPublicInstance(i.parent);
	};
	var publicPropertiesMap = /* @__PURE__ */ extend(/* @__PURE__ */ Object.create(null), {
		$: (i) => i,
		$el: (i) => i.vnode.el,
		$data: (i) => i.data,
		$props: (i) => i.props,
		$attrs: (i) => i.attrs,
		$slots: (i) => i.slots,
		$refs: (i) => i.refs,
		$parent: (i) => getPublicInstance(i.parent),
		$root: (i) => getPublicInstance(i.root),
		$host: (i) => i.ce,
		$emit: (i) => i.emit,
		$options: (i) => resolveMergedOptions(i),
		$forceUpdate: (i) => i.f || (i.f = () => {
			queueJob(i.update);
		}),
		$nextTick: (i) => i.n || (i.n = nextTick.bind(i.proxy)),
		$watch: (i) => instanceWatch.bind(i)
	});
	var hasSetupBinding = (state, key) => state !== EMPTY_OBJ && !state.__isScriptSetup && hasOwn$1(state, key);
	var PublicInstanceProxyHandlers = {
		get({ _: instance }, key) {
			if (key === "__v_skip") return true;
			const { ctx, setupState, data, props, accessCache, type, appContext } = instance;
			if (key[0] !== "$") {
				const n = accessCache[key];
				if (n !== void 0) switch (n) {
					case 1: return setupState[key];
					case 2: return data[key];
					case 4: return ctx[key];
					case 3: return props[key];
				}
				else if (hasSetupBinding(setupState, key)) {
					accessCache[key] = 1;
					return setupState[key];
				} else if (data !== EMPTY_OBJ && hasOwn$1(data, key)) {
					accessCache[key] = 2;
					return data[key];
				} else if (hasOwn$1(props, key)) {
					accessCache[key] = 3;
					return props[key];
				} else if (ctx !== EMPTY_OBJ && hasOwn$1(ctx, key)) {
					accessCache[key] = 4;
					return ctx[key];
				} else if (shouldCacheAccess) accessCache[key] = 0;
			}
			const publicGetter = publicPropertiesMap[key];
			let cssModule, globalProperties;
			if (publicGetter) {
				if (key === "$attrs") track(instance.attrs, "get", "");
				return publicGetter(instance);
			} else if ((cssModule = type.__cssModules) && (cssModule = cssModule[key])) return cssModule;
			else if (ctx !== EMPTY_OBJ && hasOwn$1(ctx, key)) {
				accessCache[key] = 4;
				return ctx[key];
			} else if (globalProperties = appContext.config.globalProperties, hasOwn$1(globalProperties, key)) return globalProperties[key];
		},
		set({ _: instance }, key, value) {
			const { data, setupState, ctx } = instance;
			if (hasSetupBinding(setupState, key)) {
				setupState[key] = value;
				return true;
			} else if (data !== EMPTY_OBJ && hasOwn$1(data, key)) {
				data[key] = value;
				return true;
			} else if (hasOwn$1(instance.props, key)) return false;
			if (key[0] === "$" && key.slice(1) in instance) return false;
			else ctx[key] = value;
			return true;
		},
		has({ _: { data, setupState, accessCache, ctx, appContext, props, type } }, key) {
			let cssModules;
			return !!(accessCache[key] || data !== EMPTY_OBJ && key[0] !== "$" && hasOwn$1(data, key) || hasSetupBinding(setupState, key) || hasOwn$1(props, key) || hasOwn$1(ctx, key) || hasOwn$1(publicPropertiesMap, key) || hasOwn$1(appContext.config.globalProperties, key) || (cssModules = type.__cssModules) && cssModules[key]);
		},
		defineProperty(target, key, descriptor) {
			if (descriptor.get != null) target._.accessCache[key] = 0;
			else if (hasOwn$1(descriptor, "value")) this.set(target, key, descriptor.value, null);
			return Reflect.defineProperty(target, key, descriptor);
		}
	};
	function normalizePropsOrEmits(props) {
		return isArray(props) ? props.reduce((normalized, p) => (normalized[p] = null, normalized), {}) : props;
	}
	var shouldCacheAccess = true;
	function applyOptions(instance) {
		const options = resolveMergedOptions(instance);
		const publicThis = instance.proxy;
		const ctx = instance.ctx;
		shouldCacheAccess = false;
		if (options.beforeCreate) callHook(options.beforeCreate, instance, "bc");
		const { data: dataOptions, computed: computedOptions, methods, watch: watchOptions, provide: provideOptions, inject: injectOptions, created, beforeMount, mounted, beforeUpdate, updated, activated, deactivated, beforeDestroy, beforeUnmount, destroyed, unmounted, render, renderTracked, renderTriggered, errorCaptured, serverPrefetch, expose, inheritAttrs, components, directives, filters } = options;
		const checkDuplicateProperties = null;
		if (injectOptions) resolveInjections(injectOptions, ctx, checkDuplicateProperties);
		if (methods) for (const key in methods) {
			const methodHandler = methods[key];
			if (isFunction(methodHandler)) ctx[key] = methodHandler.bind(publicThis);
		}
		if (dataOptions) {
			const data = dataOptions.call(publicThis, publicThis);
			if (!isObject$1(data)) {} else instance.data = /* @__PURE__ */ reactive(data);
		}
		shouldCacheAccess = true;
		if (computedOptions) for (const key in computedOptions) {
			const opt = computedOptions[key];
			const c = computed({
				get: isFunction(opt) ? opt.bind(publicThis, publicThis) : isFunction(opt.get) ? opt.get.bind(publicThis, publicThis) : NOOP,
				set: !isFunction(opt) && isFunction(opt.set) ? opt.set.bind(publicThis) : NOOP
			});
			Object.defineProperty(ctx, key, {
				enumerable: true,
				configurable: true,
				get: () => c.value,
				set: (v) => c.value = v
			});
		}
		if (watchOptions) for (const key in watchOptions) createWatcher(watchOptions[key], ctx, publicThis, key);
		if (provideOptions) {
			const provides = isFunction(provideOptions) ? provideOptions.call(publicThis) : provideOptions;
			Reflect.ownKeys(provides).forEach((key) => {
				provide(key, provides[key]);
			});
		}
		if (created) callHook(created, instance, "c");
		function registerLifecycleHook(register, hook) {
			if (isArray(hook)) hook.forEach((_hook) => register(_hook.bind(publicThis)));
			else if (hook) register(hook.bind(publicThis));
		}
		registerLifecycleHook(onBeforeMount, beforeMount);
		registerLifecycleHook(onMounted, mounted);
		registerLifecycleHook(onBeforeUpdate, beforeUpdate);
		registerLifecycleHook(onUpdated, updated);
		registerLifecycleHook(onActivated, activated);
		registerLifecycleHook(onDeactivated, deactivated);
		registerLifecycleHook(onErrorCaptured, errorCaptured);
		registerLifecycleHook(onRenderTracked, renderTracked);
		registerLifecycleHook(onRenderTriggered, renderTriggered);
		registerLifecycleHook(onBeforeUnmount, beforeUnmount);
		registerLifecycleHook(onUnmounted, unmounted);
		registerLifecycleHook(onServerPrefetch, serverPrefetch);
		if (isArray(expose)) {
			if (expose.length) {
				const exposed = instance.exposed || (instance.exposed = {});
				expose.forEach((key) => {
					Object.defineProperty(exposed, key, {
						get: () => publicThis[key],
						set: (val) => publicThis[key] = val,
						enumerable: true
					});
				});
			} else if (!instance.exposed) instance.exposed = {};
		}
		if (render && instance.render === NOOP) instance.render = render;
		if (inheritAttrs != null) instance.inheritAttrs = inheritAttrs;
		if (components) instance.components = components;
		if (directives) instance.directives = directives;
		if (serverPrefetch) markAsyncBoundary(instance);
	}
	function resolveInjections(injectOptions, ctx, checkDuplicateProperties = NOOP) {
		if (isArray(injectOptions)) injectOptions = normalizeInject(injectOptions);
		for (const key in injectOptions) {
			const opt = injectOptions[key];
			let injected;
			if (isObject$1(opt)) {
				if ("default" in opt) injected = inject(opt.from || key, opt.default, true);
				else injected = inject(opt.from || key);
			} else injected = inject(opt);
			if (/* @__PURE__ */ isRef(injected)) Object.defineProperty(ctx, key, {
				enumerable: true,
				configurable: true,
				get: () => injected.value,
				set: (v) => injected.value = v
			});
			else ctx[key] = injected;
		}
	}
	function callHook(hook, instance, type) {
		callWithAsyncErrorHandling(isArray(hook) ? hook.map((h) => h.bind(instance.proxy)) : hook.bind(instance.proxy), instance, type);
	}
	function createWatcher(raw, ctx, publicThis, key) {
		let getter = key.includes(".") ? createPathGetter(publicThis, key) : () => publicThis[key];
		if (isString(raw)) {
			const handler = ctx[raw];
			if (isFunction(handler)) watch(getter, handler);
		} else if (isFunction(raw)) watch(getter, raw.bind(publicThis));
		else if (isObject$1(raw)) {
			if (isArray(raw)) raw.forEach((r) => createWatcher(r, ctx, publicThis, key));
			else {
				const handler = isFunction(raw.handler) ? raw.handler.bind(publicThis) : ctx[raw.handler];
				if (isFunction(handler)) watch(getter, handler, raw);
			}
		}
	}
	function resolveMergedOptions(instance) {
		const base = instance.type;
		const { mixins, extends: extendsOptions } = base;
		const { mixins: globalMixins, optionsCache: cache, config: { optionMergeStrategies } } = instance.appContext;
		const cached = cache.get(base);
		let resolved;
		if (cached) resolved = cached;
		else if (!globalMixins.length && !mixins && !extendsOptions) resolved = base;
		else {
			resolved = {};
			if (globalMixins.length) globalMixins.forEach((m) => mergeOptions(resolved, m, optionMergeStrategies, true));
			mergeOptions(resolved, base, optionMergeStrategies);
		}
		if (isObject$1(base)) cache.set(base, resolved);
		return resolved;
	}
	function mergeOptions(to, from, strats, asMixin = false) {
		const { mixins, extends: extendsOptions } = from;
		if (extendsOptions) mergeOptions(to, extendsOptions, strats, true);
		if (mixins) mixins.forEach((m) => mergeOptions(to, m, strats, true));
		for (const key in from) if (asMixin && key === "expose") {} else {
			const strat = internalOptionMergeStrats[key] || strats && strats[key];
			to[key] = strat ? strat(to[key], from[key]) : from[key];
		}
		return to;
	}
	var internalOptionMergeStrats = {
		data: mergeDataFn,
		props: mergeEmitsOrPropsOptions,
		emits: mergeEmitsOrPropsOptions,
		methods: mergeObjectOptions,
		computed: mergeObjectOptions,
		beforeCreate: mergeAsArray,
		created: mergeAsArray,
		beforeMount: mergeAsArray,
		mounted: mergeAsArray,
		beforeUpdate: mergeAsArray,
		updated: mergeAsArray,
		beforeDestroy: mergeAsArray,
		beforeUnmount: mergeAsArray,
		destroyed: mergeAsArray,
		unmounted: mergeAsArray,
		activated: mergeAsArray,
		deactivated: mergeAsArray,
		errorCaptured: mergeAsArray,
		serverPrefetch: mergeAsArray,
		components: mergeObjectOptions,
		directives: mergeObjectOptions,
		watch: mergeWatchOptions,
		provide: mergeDataFn,
		inject: mergeInject
	};
	function mergeDataFn(to, from) {
		if (!from) return to;
		if (!to) return from;
		return function mergedDataFn() {
			return extend(isFunction(to) ? to.call(this, this) : to, isFunction(from) ? from.call(this, this) : from);
		};
	}
	function mergeInject(to, from) {
		return mergeObjectOptions(normalizeInject(to), normalizeInject(from));
	}
	function normalizeInject(raw) {
		if (isArray(raw)) {
			const res = {};
			for (let i = 0; i < raw.length; i++) res[raw[i]] = raw[i];
			return res;
		}
		return raw;
	}
	function mergeAsArray(to, from) {
		return to ? [...new Set([].concat(to, from))] : from;
	}
	function mergeObjectOptions(to, from) {
		return to ? extend(/* @__PURE__ */ Object.create(null), to, from) : from;
	}
	function mergeEmitsOrPropsOptions(to, from) {
		if (to) {
			if (isArray(to) && isArray(from)) return [.../* @__PURE__ */ new Set([...to, ...from])];
			return extend(/* @__PURE__ */ Object.create(null), normalizePropsOrEmits(to), normalizePropsOrEmits(from != null ? from : {}));
		} else return from;
	}
	function mergeWatchOptions(to, from) {
		if (!to) return from;
		if (!from) return to;
		const merged = extend(/* @__PURE__ */ Object.create(null), to);
		for (const key in from) merged[key] = mergeAsArray(to[key], from[key]);
		return merged;
	}
	function createAppContext() {
		return {
			app: null,
			config: {
				isNativeTag: NO,
				performance: false,
				globalProperties: {},
				optionMergeStrategies: {},
				errorHandler: void 0,
				warnHandler: void 0,
				compilerOptions: {}
			},
			mixins: [],
			components: {},
			directives: {},
			provides: /* @__PURE__ */ Object.create(null),
			optionsCache: /* @__PURE__ */ new WeakMap(),
			propsCache: /* @__PURE__ */ new WeakMap(),
			emitsCache: /* @__PURE__ */ new WeakMap()
		};
	}
	var uid$1 = 0;
	function createAppAPI(render, hydrate) {
		return function createApp(rootComponent, rootProps = null) {
			if (!isFunction(rootComponent)) rootComponent = extend({}, rootComponent);
			if (rootProps != null && !isObject$1(rootProps)) rootProps = null;
			const context = createAppContext();
			const installedPlugins = /* @__PURE__ */ new WeakSet();
			const pluginCleanupFns = [];
			let isMounted = false;
			const app = context.app = {
				_uid: uid$1++,
				_component: rootComponent,
				_props: rootProps,
				_container: null,
				_context: context,
				_instance: null,
				version,
				get config() {
					return context.config;
				},
				set config(v) {},
				use(plugin, ...options) {
					if (installedPlugins.has(plugin)) {} else if (plugin && isFunction(plugin.install)) {
						installedPlugins.add(plugin);
						plugin.install(app, ...options);
					} else if (isFunction(plugin)) {
						installedPlugins.add(plugin);
						plugin(app, ...options);
					}
					return app;
				},
				mixin(mixin) {
					if (!context.mixins.includes(mixin)) context.mixins.push(mixin);
					return app;
				},
				component(name, component) {
					if (!component) return context.components[name];
					context.components[name] = component;
					return app;
				},
				directive(name, directive) {
					if (!directive) return context.directives[name];
					context.directives[name] = directive;
					return app;
				},
				mount(rootContainer, isHydrate, namespace) {
					if (!isMounted) {
						const vnode = app._ceVNode || createVNode(rootComponent, rootProps);
						vnode.appContext = context;
						if (namespace === true) namespace = "svg";
						else if (namespace === false) namespace = void 0;
						if (isHydrate && hydrate) hydrate(vnode, rootContainer);
						else render(vnode, rootContainer, namespace);
						isMounted = true;
						app._container = rootContainer;
						rootContainer.__vue_app__ = app;
						return getComponentPublicInstance(vnode.component);
					}
				},
				onUnmount(cleanupFn) {
					pluginCleanupFns.push(cleanupFn);
				},
				unmount() {
					if (isMounted) {
						callWithAsyncErrorHandling(pluginCleanupFns, app._instance, 16);
						render(null, app._container);
						delete app._container.__vue_app__;
					}
				},
				provide(key, value) {
					context.provides[key] = value;
					return app;
				},
				runWithContext(fn) {
					const lastApp = currentApp;
					currentApp = app;
					try {
						return fn();
					} finally {
						currentApp = lastApp;
					}
				}
			};
			return app;
		};
	}
	var currentApp = null;
	var getModelModifiers = (props, modelName) => {
		return modelName === "modelValue" || modelName === "model-value" ? props.modelModifiers : props[`${modelName}Modifiers`] || props[`${camelize(modelName)}Modifiers`] || props[`${hyphenate(modelName)}Modifiers`];
	};
	function emit(instance, event, ...rawArgs) {
		if (instance.isUnmounted) return;
		const props = instance.vnode.props || EMPTY_OBJ;
		let args = rawArgs;
		const isModelListener = event.startsWith("update:");
		const modifiers = isModelListener && getModelModifiers(props, event.slice(7));
		if (modifiers) {
			if (modifiers.trim) args = rawArgs.map((a) => isString(a) ? a.trim() : a);
			if (modifiers.number) args = args.map(looseToNumber);
		}
		let handlerName;
		let handler = props[handlerName = toHandlerKey(event)] || props[handlerName = toHandlerKey(camelize(event))];
		if (!handler && isModelListener) handler = props[handlerName = toHandlerKey(hyphenate(event))];
		if (handler) callWithAsyncErrorHandling(handler, instance, 6, args);
		const onceHandler = props[handlerName + `Once`];
		if (onceHandler) {
			if (!instance.emitted) instance.emitted = {};
			else if (instance.emitted[handlerName]) return;
			instance.emitted[handlerName] = true;
			callWithAsyncErrorHandling(onceHandler, instance, 6, args);
		}
	}
	var mixinEmitsCache = /* @__PURE__ */ new WeakMap();
	function normalizeEmitsOptions(comp, appContext, asMixin = false) {
		const cache = asMixin ? mixinEmitsCache : appContext.emitsCache;
		const cached = cache.get(comp);
		if (cached !== void 0) return cached;
		const raw = comp.emits;
		let normalized = {};
		let hasExtends = false;
		if (!isFunction(comp)) {
			const extendEmits = (raw2) => {
				const normalizedFromExtend = normalizeEmitsOptions(raw2, appContext, true);
				if (normalizedFromExtend) {
					hasExtends = true;
					extend(normalized, normalizedFromExtend);
				}
			};
			if (!asMixin && appContext.mixins.length) appContext.mixins.forEach(extendEmits);
			if (comp.extends) extendEmits(comp.extends);
			if (comp.mixins) comp.mixins.forEach(extendEmits);
		}
		if (!raw && !hasExtends) {
			if (isObject$1(comp)) cache.set(comp, null);
			return null;
		}
		if (isArray(raw)) raw.forEach((key) => normalized[key] = null);
		else extend(normalized, raw);
		if (isObject$1(comp)) cache.set(comp, normalized);
		return normalized;
	}
	function isEmitListener(options, key) {
		if (!options || !isOn(key)) return false;
		key = key.slice(2);
		key = key === "Once" ? key : key.replace(/Once$/, "");
		return hasOwn$1(options, key[0].toLowerCase() + key.slice(1)) || hasOwn$1(options, hyphenate(key)) || hasOwn$1(options, key);
	}
	function renderComponentRoot$1(instance) {
		const { type: Component, vnode, proxy, withProxy, propsOptions: [propsOptions], slots, attrs, emit, render, renderCache, props, data, setupState, ctx, inheritAttrs } = instance;
		const prev = setCurrentRenderingInstance$1(instance);
		let result;
		let fallthroughAttrs;
		try {
			if (vnode.shapeFlag & 4) {
				const proxyToUse = withProxy || proxy;
				const thisProxy = proxyToUse;
				result = normalizeVNode$1(render.call(thisProxy, proxyToUse, renderCache, props, setupState, data, ctx));
				fallthroughAttrs = attrs;
			} else {
				const render2 = Component;
				result = normalizeVNode$1(render2.length > 1 ? render2(props, {
					attrs,
					slots,
					emit
				}) : render2(props, null));
				fallthroughAttrs = Component.props ? attrs : getFunctionalFallthrough(attrs);
			}
		} catch (err) {
			blockStack.length = 0;
			handleError(err, instance, 1);
			result = createVNode(Comment);
		}
		let root = result;
		if (fallthroughAttrs && inheritAttrs !== false) {
			const keys = Object.keys(fallthroughAttrs);
			const { shapeFlag } = root;
			if (keys.length) {
				if (shapeFlag & 7) {
					if (propsOptions && keys.some(isModelListener)) fallthroughAttrs = filterModelListeners(fallthroughAttrs, propsOptions);
					root = cloneVNode(root, fallthroughAttrs, false, true);
				}
			}
		}
		if (vnode.dirs) {
			root = cloneVNode(root, null, false, true);
			root.dirs = root.dirs ? root.dirs.concat(vnode.dirs) : vnode.dirs;
		}
		if (vnode.transition) setTransitionHooks(isTeleport(root.type) ? getInnerChild$1(root) || root : root, vnode.transition);
		result = root;
		setCurrentRenderingInstance$1(prev);
		return result;
	}
	function filterSingleRoot(children, recurse = true) {
		let singleRoot;
		for (let i = 0; i < children.length; i++) {
			const child = children[i];
			if (isVNode$2(child)) {
				if (child.type !== Comment || child.children === "v-if") {
					if (singleRoot) return;
					else singleRoot = child;
				}
			} else return;
		}
		return singleRoot;
	}
	var getFunctionalFallthrough = (attrs) => {
		let res;
		for (const key in attrs) if (key === "class" || key === "style" || isOn(key)) (res || (res = {}))[key] = attrs[key];
		return res;
	};
	var filterModelListeners = (attrs, props) => {
		const res = {};
		for (const key in attrs) if (!isModelListener(key) || !(key.slice(9) in props)) res[key] = attrs[key];
		return res;
	};
	function shouldUpdateComponent(prevVNode, nextVNode, optimized) {
		const { props: prevProps, children: prevChildren, component } = prevVNode;
		const { props: nextProps, children: nextChildren, patchFlag } = nextVNode;
		const emits = component.emitsOptions;
		if (nextVNode.dirs || nextVNode.transition) return true;
		if (optimized && patchFlag >= 0) {
			if (patchFlag & 1024) return true;
			if (patchFlag & 16) {
				if (!prevProps) return !!nextProps;
				return hasPropsChanged(prevProps, nextProps, emits);
			} else if (patchFlag & 8) {
				const dynamicProps = nextVNode.dynamicProps;
				for (let i = 0; i < dynamicProps.length; i++) {
					const key = dynamicProps[i];
					if (hasPropValueChanged(nextProps, prevProps, key) && !isEmitListener(emits, key)) return true;
				}
			}
		} else {
			if (prevChildren || nextChildren) {
				if (!nextChildren || !nextChildren.$stable) return true;
			}
			if (prevProps === nextProps) return false;
			if (!prevProps) return !!nextProps;
			if (!nextProps) return true;
			return hasPropsChanged(prevProps, nextProps, emits);
		}
		return false;
	}
	function hasPropsChanged(prevProps, nextProps, emitsOptions) {
		const nextKeys = Object.keys(nextProps);
		if (nextKeys.length !== Object.keys(prevProps).length) return true;
		for (let i = 0; i < nextKeys.length; i++) {
			const key = nextKeys[i];
			if (!hasOwn$1(prevProps, key) || hasPropValueChanged(nextProps, prevProps, key) && !isEmitListener(emitsOptions, key)) return true;
		}
		return false;
	}
	function hasPropValueChanged(nextProps, prevProps, key) {
		const nextProp = nextProps[key];
		const prevProp = prevProps[key];
		if (key === "style" && isObject$1(nextProp) && isObject$1(prevProp)) return !looseEqual(nextProp, prevProp);
		return nextProp !== prevProp;
	}
	function updateHOCHostEl({ vnode, parent, suspense }, el) {
		while (parent) {
			const root = parent.subTree;
			if (root.suspense && root.suspense.activeBranch === vnode) {
				root.suspense.vnode.el = root.el = el;
				vnode = root;
			}
			if (root === vnode) {
				(vnode = parent.vnode).el = el;
				parent = parent.parent;
			} else break;
		}
		if (suspense && suspense.activeBranch === vnode) suspense.vnode.el = el;
	}
	var internalObjectProto = {};
	var createInternalObject = () => Object.create(internalObjectProto);
	var isInternalObject = (obj) => Object.getPrototypeOf(obj) === internalObjectProto;
	function initProps(instance, rawProps, isStateful, isSSR = false) {
		const props = {};
		const attrs = createInternalObject();
		instance.propsDefaults = /* @__PURE__ */ Object.create(null);
		setFullProps(instance, rawProps, props, attrs);
		for (const key in instance.propsOptions[0]) if (!(key in props)) props[key] = void 0;
		if (isStateful) instance.props = isSSR ? props : /* @__PURE__ */ shallowReactive(props);
		else if (!instance.type.props) instance.props = attrs;
		else instance.props = props;
		instance.attrs = attrs;
	}
	function updateProps(instance, rawProps, rawPrevProps, optimized) {
		const { props, attrs, vnode: { patchFlag } } = instance;
		const rawCurrentProps = /* @__PURE__ */ toRaw(props);
		const [options] = instance.propsOptions;
		let hasAttrsChanged = false;
		if ((optimized || patchFlag > 0) && !(patchFlag & 16)) {
			if (patchFlag & 8) {
				const propsToUpdate = instance.vnode.dynamicProps;
				for (let i = 0; i < propsToUpdate.length; i++) {
					let key = propsToUpdate[i];
					if (isEmitListener(instance.emitsOptions, key)) continue;
					const value = rawProps[key];
					if (options) {
						if (hasOwn$1(attrs, key)) {
							if (value !== attrs[key]) {
								attrs[key] = value;
								hasAttrsChanged = true;
							}
						} else {
							const camelizedKey = camelize(key);
							props[camelizedKey] = resolvePropValue(options, rawCurrentProps, camelizedKey, value, instance, false);
						}
					} else if (value !== attrs[key]) {
						attrs[key] = value;
						hasAttrsChanged = true;
					}
				}
			}
		} else {
			if (setFullProps(instance, rawProps, props, attrs)) hasAttrsChanged = true;
			let kebabKey;
			for (const key in rawCurrentProps) if (!rawProps || !hasOwn$1(rawProps, key) && ((kebabKey = hyphenate(key)) === key || !hasOwn$1(rawProps, kebabKey))) {
				if (options) {
					if (rawPrevProps && (rawPrevProps[key] !== void 0 || rawPrevProps[kebabKey] !== void 0)) props[key] = resolvePropValue(options, rawCurrentProps, key, void 0, instance, true);
				} else delete props[key];
			}
			if (attrs !== rawCurrentProps) {
				for (const key in attrs) if (!rawProps || !hasOwn$1(rawProps, key) && true) {
					delete attrs[key];
					hasAttrsChanged = true;
				}
			}
		}
		if (hasAttrsChanged) trigger(instance.attrs, "set", "");
	}
	function setFullProps(instance, rawProps, props, attrs) {
		const [options, needCastKeys] = instance.propsOptions;
		let hasAttrsChanged = false;
		let rawCastValues;
		if (rawProps) for (let key in rawProps) {
			if (isReservedProp(key)) continue;
			const value = rawProps[key];
			let camelKey;
			if (options && hasOwn$1(options, camelKey = camelize(key))) {
				if (!needCastKeys || !needCastKeys.includes(camelKey)) props[camelKey] = value;
				else (rawCastValues || (rawCastValues = {}))[camelKey] = value;
			} else if (!isEmitListener(instance.emitsOptions, key)) {
				if (!(key in attrs) || value !== attrs[key]) {
					attrs[key] = value;
					hasAttrsChanged = true;
				}
			}
		}
		if (needCastKeys) {
			const rawCurrentProps = /* @__PURE__ */ toRaw(props);
			const castValues = rawCastValues || EMPTY_OBJ;
			for (let i = 0; i < needCastKeys.length; i++) {
				const key = needCastKeys[i];
				props[key] = resolvePropValue(options, rawCurrentProps, key, castValues[key], instance, !hasOwn$1(castValues, key));
			}
		}
		return hasAttrsChanged;
	}
	function resolvePropValue(options, props, key, value, instance, isAbsent) {
		const opt = options[key];
		if (opt != null) {
			const hasDefault = hasOwn$1(opt, "default");
			if (hasDefault && value === void 0) {
				const defaultValue = opt.default;
				if (opt.type !== Function && !opt.skipFactory && isFunction(defaultValue)) {
					const { propsDefaults } = instance;
					if (key in propsDefaults) value = propsDefaults[key];
					else {
						const reset = setCurrentInstance(instance);
						value = propsDefaults[key] = defaultValue.call(null, props);
						reset();
					}
				} else value = defaultValue;
				if (instance.ce) instance.ce._setProp(key, value);
			}
			if (opt[0]) {
				if (isAbsent && !hasDefault) value = false;
				else if (opt[1] && (value === "" || value === hyphenate(key))) value = true;
			}
		}
		return value;
	}
	var mixinPropsCache = /* @__PURE__ */ new WeakMap();
	function normalizePropsOptions(comp, appContext, asMixin = false) {
		const cache = asMixin ? mixinPropsCache : appContext.propsCache;
		const cached = cache.get(comp);
		if (cached) return cached;
		const raw = comp.props;
		const normalized = {};
		const needCastKeys = [];
		let hasExtends = false;
		if (!isFunction(comp)) {
			const extendProps = (raw2) => {
				hasExtends = true;
				const [props, keys] = normalizePropsOptions(raw2, appContext, true);
				extend(normalized, props);
				if (keys) needCastKeys.push(...keys);
			};
			if (!asMixin && appContext.mixins.length) appContext.mixins.forEach(extendProps);
			if (comp.extends) extendProps(comp.extends);
			if (comp.mixins) comp.mixins.forEach(extendProps);
		}
		if (!raw && !hasExtends) {
			if (isObject$1(comp)) cache.set(comp, EMPTY_ARR);
			return EMPTY_ARR;
		}
		if (isArray(raw)) for (let i = 0; i < raw.length; i++) {
			const normalizedKey = camelize(raw[i]);
			if (validatePropName(normalizedKey)) normalized[normalizedKey] = EMPTY_OBJ;
		}
		else if (raw) for (const key in raw) {
			const normalizedKey = camelize(key);
			if (validatePropName(normalizedKey)) {
				const opt = raw[key];
				const prop = normalized[normalizedKey] = isArray(opt) || isFunction(opt) ? { type: opt } : extend({}, opt);
				const propType = prop.type;
				let shouldCast = false;
				let shouldCastTrue = true;
				if (isArray(propType)) for (let index = 0; index < propType.length; ++index) {
					const type = propType[index];
					const typeName = isFunction(type) && type.name;
					if (typeName === "Boolean") {
						shouldCast = true;
						break;
					} else if (typeName === "String") shouldCastTrue = false;
				}
				else shouldCast = isFunction(propType) && propType.name === "Boolean";
				prop[0] = shouldCast;
				prop[1] = shouldCastTrue;
				if (shouldCast || hasOwn$1(prop, "default")) needCastKeys.push(normalizedKey);
			}
		}
		const res = [normalized, needCastKeys];
		if (isObject$1(comp)) cache.set(comp, res);
		return res;
	}
	function validatePropName(key) {
		if (key[0] !== "$" && !isReservedProp(key)) return true;
		return false;
	}
	var isInternalKey = (key) => key === "_" || key === "_ctx" || key === "$stable";
	var normalizeSlotValue = (value) => isArray(value) ? value.map(normalizeVNode$1) : [normalizeVNode$1(value)];
	var normalizeSlot = (key, rawSlot, ctx) => {
		if (rawSlot._n) return rawSlot;
		const normalized = withCtx((...args) => {
			return normalizeSlotValue(rawSlot(...args));
		}, ctx);
		normalized._c = false;
		return normalized;
	};
	var normalizeObjectSlots = (rawSlots, slots, instance) => {
		const ctx = rawSlots._ctx;
		for (const key in rawSlots) {
			if (isInternalKey(key)) continue;
			const value = rawSlots[key];
			if (isFunction(value)) slots[key] = normalizeSlot(key, value, ctx);
			else if (value != null) {
				const normalized = normalizeSlotValue(value);
				slots[key] = () => normalized;
			}
		}
	};
	var normalizeVNodeSlots = (instance, children) => {
		const normalized = normalizeSlotValue(children);
		instance.slots.default = () => normalized;
	};
	var assignSlots = (slots, children, optimized) => {
		for (const key in children) if (optimized || !isInternalKey(key)) slots[key] = children[key];
	};
	var initSlots = (instance, children, optimized) => {
		const slots = instance.slots = createInternalObject();
		if (instance.vnode.shapeFlag & 32) {
			const type = children._;
			if (type) {
				assignSlots(slots, children, optimized);
				if (optimized) def(slots, "_", type, true);
			} else normalizeObjectSlots(children, slots);
		} else if (children) normalizeVNodeSlots(instance, children);
	};
	var updateSlots = (instance, children, optimized) => {
		const { vnode, slots } = instance;
		let needDeletionCheck = true;
		let deletionComparisonTarget = EMPTY_OBJ;
		if (vnode.shapeFlag & 32) {
			const type = children._;
			if (type) {
				if (optimized && type === 1) needDeletionCheck = false;
				else assignSlots(slots, children, optimized);
			} else {
				needDeletionCheck = !children.$stable;
				normalizeObjectSlots(children, slots);
			}
			deletionComparisonTarget = children;
		} else if (children) {
			normalizeVNodeSlots(instance, children);
			deletionComparisonTarget = { default: 1 };
		}
		if (needDeletionCheck) {
			for (const key in slots) if (!isInternalKey(key) && deletionComparisonTarget[key] == null) delete slots[key];
		}
	};
	var queuePostRenderEffect = queueEffectWithSuspense;
	function createRenderer(options) {
		return baseCreateRenderer(options);
	}
	function createHydrationRenderer(options) {
		return baseCreateRenderer(options, createHydrationFunctions);
	}
	function baseCreateRenderer(options, createHydrationFns) {
		const target = getGlobalThis();
		target.__VUE__ = true;
		const { insert: hostInsert, remove: hostRemove, patchProp: hostPatchProp, createElement: hostCreateElement, createText: hostCreateText, createComment: hostCreateComment, setText: hostSetText, setElementText: hostSetElementText, parentNode: hostParentNode, nextSibling: hostNextSibling, setScopeId: hostSetScopeId = NOOP, insertStaticContent: hostInsertStaticContent } = options;
		const patch = (n1, n2, container, anchor = null, parentComponent = null, parentSuspense = null, namespace = void 0, slotScopeIds = null, optimized = !!n2.dynamicChildren) => {
			if (n1 === n2) return;
			if (n1 && !isSameVNodeType(n1, n2)) {
				anchor = getNextHostNode(n1);
				unmount(n1, parentComponent, parentSuspense, true);
				n1 = null;
			}
			if (n2.patchFlag === -2) {
				optimized = false;
				n2.dynamicChildren = null;
			}
			if (n2.dynamicChildren && n1 && n1.dynamicChildren && n1.dynamicChildren.hasOnce) {
				if (n2.dynamicChildren === EMPTY_ARR) n2.dynamicChildren = [];
				n2.dynamicChildren.hasOnce = true;
			}
			const { type, ref, shapeFlag } = n2;
			switch (type) {
				case Text:
					processText(n1, n2, container, anchor);
					break;
				case Comment:
					processCommentNode(n1, n2, container, anchor);
					break;
				case Static:
					if (n1 == null) mountStaticNode(n2, container, anchor, namespace);
					break;
				case Fragment:
					processFragment(n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
					break;
				default: if (shapeFlag & 1) processElement(n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				else if (shapeFlag & 6) processComponent(n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				else if (shapeFlag & 64) type.process(n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized, internals);
				else if (shapeFlag & 128) type.process(n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized, internals);
			}
			if (ref != null && parentComponent) setRef(ref, n1 && n1.ref, parentSuspense, n2 || n1, !n2);
			else if (ref == null && n1 && n1.ref != null) setRef(n1.ref, null, parentSuspense, n1, true);
		};
		const processText = (n1, n2, container, anchor) => {
			if (n1 == null) hostInsert(n2.el = hostCreateText(n2.children), container, anchor);
			else {
				const el = n2.el = n1.el;
				if (n2.children !== n1.children) hostSetText(el, n2.children);
			}
		};
		const processCommentNode = (n1, n2, container, anchor) => {
			if (n1 == null) hostInsert(n2.el = hostCreateComment(n2.children || ""), container, anchor);
			else n2.el = n1.el;
		};
		const mountStaticNode = (n2, container, anchor, namespace) => {
			[n2.el, n2.anchor] = hostInsertStaticContent(n2.children, container, anchor, namespace, n2.el, n2.anchor);
		};
		const moveStaticNode = ({ el, anchor }, container, nextSibling) => {
			let next;
			while (el && el !== anchor) {
				next = hostNextSibling(el);
				hostInsert(el, container, nextSibling);
				el = next;
			}
			hostInsert(anchor, container, nextSibling);
		};
		const removeStaticNode = ({ el, anchor }) => {
			let next;
			while (el && el !== anchor) {
				next = hostNextSibling(el);
				hostRemove(el);
				el = next;
			}
			hostRemove(anchor);
		};
		const processElement = (n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			if (n2.type === "svg") namespace = "svg";
			else if (n2.type === "math") namespace = "mathml";
			if (n1 == null) mountElement(n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
			else {
				const customElement = n1.el && n1.el._isVueCE ? n1.el : null;
				try {
					if (customElement) customElement._beginPatch();
					patchElement(n1, n2, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				} finally {
					if (customElement) customElement._endPatch();
				}
			}
		};
		const mountElement = (vnode, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			let el;
			let vnodeHook;
			const { props, shapeFlag, transition, dirs } = vnode;
			el = vnode.el = hostCreateElement(vnode.type, namespace, props && props.is, props);
			if (shapeFlag & 8) hostSetElementText(el, vnode.children);
			else if (shapeFlag & 16) mountChildren(vnode.children, el, null, parentComponent, parentSuspense, resolveChildrenNamespace(vnode, namespace), slotScopeIds, optimized);
			if (dirs) invokeDirectiveHook(vnode, null, parentComponent, "created");
			setScopeId(el, vnode, vnode.scopeId, slotScopeIds, parentComponent);
			if (props) {
				for (const key in props) if (key !== "value" && !isReservedProp(key)) hostPatchProp(el, key, null, props[key], namespace, parentComponent);
				if ("value" in props) hostPatchProp(el, "value", null, props.value, namespace);
				if (vnodeHook = props.onVnodeBeforeMount) invokeVNodeHook(vnodeHook, parentComponent, vnode);
			}
			if (dirs) invokeDirectiveHook(vnode, null, parentComponent, "beforeMount");
			const needCallTransitionHooks = needTransition(parentSuspense, transition);
			if (needCallTransitionHooks) transition.beforeEnter(el);
			else if (transition && !transition.persisted) el[deferredEnterKey] = true;
			hostInsert(el, container, anchor);
			if ((vnodeHook = props && props.onVnodeMounted) || needCallTransitionHooks || dirs) queuePostRenderEffect(() => {
				try {
					vnodeHook && invokeVNodeHook(vnodeHook, parentComponent, vnode);
					needCallTransitionHooks && transition.enter(el);
					dirs && invokeDirectiveHook(vnode, null, parentComponent, "mounted");
				} finally {}
			}, parentSuspense);
		};
		const setScopeId = (el, vnode, scopeId, slotScopeIds, parentComponent) => {
			if (scopeId) hostSetScopeId(el, scopeId);
			if (slotScopeIds) for (let i = 0; i < slotScopeIds.length; i++) hostSetScopeId(el, slotScopeIds[i]);
			if (parentComponent) {
				let subTree = parentComponent.subTree;
				if (vnode === subTree || isSuspense(subTree.type) && (subTree.ssContent === vnode || subTree.ssFallback === vnode)) {
					const parentVNode = parentComponent.vnode;
					setScopeId(el, parentVNode, parentVNode.scopeId, parentVNode.slotScopeIds, parentComponent.parent);
				}
			}
		};
		const mountChildren = (children, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized, start = 0) => {
			for (let i = start; i < children.length; i++) {
				const child = children[i] = optimized ? cloneIfMounted(children[i]) : normalizeVNode$1(children[i]);
				patch(null, child, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
			}
		};
		const patchElement = (n1, n2, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			const el = n2.el = n1.el;
			let { patchFlag, dynamicChildren, dirs } = n2;
			patchFlag |= n1.patchFlag & 16;
			const oldProps = n1.props || EMPTY_OBJ;
			const newProps = n2.props || EMPTY_OBJ;
			let vnodeHook;
			parentComponent && toggleRecurse(parentComponent, false);
			if (vnodeHook = newProps.onVnodeBeforeUpdate) invokeVNodeHook(vnodeHook, parentComponent, n2, n1);
			if (dirs) invokeDirectiveHook(n2, n1, parentComponent, "beforeUpdate");
			parentComponent && toggleRecurse(parentComponent, true);
			if (dynamicChildren && (!n1.dynamicChildren || n1.dynamicChildren.length !== dynamicChildren.length)) {
				patchFlag = 0;
				optimized = false;
				dynamicChildren = null;
			}
			if (oldProps.innerHTML && newProps.innerHTML == null || oldProps.textContent && newProps.textContent == null) hostSetElementText(el, "");
			if (dynamicChildren) patchBlockChildren(n1.dynamicChildren, dynamicChildren, el, parentComponent, parentSuspense, resolveChildrenNamespace(n2, namespace), slotScopeIds);
			else if (!optimized) patchChildren(n1, n2, el, null, parentComponent, parentSuspense, resolveChildrenNamespace(n2, namespace), slotScopeIds, false);
			if (patchFlag > 0) {
				if (patchFlag & 16) patchProps(el, oldProps, newProps, parentComponent, namespace);
				else {
					if (patchFlag & 2) {
						if (oldProps.class !== newProps.class) hostPatchProp(el, "class", null, newProps.class, namespace);
					}
					if (patchFlag & 4) hostPatchProp(el, "style", oldProps.style, newProps.style, namespace);
					if (patchFlag & 8) {
						const propsToUpdate = n2.dynamicProps;
						for (let i = 0; i < propsToUpdate.length; i++) {
							const key = propsToUpdate[i];
							const prev = oldProps[key];
							const next = newProps[key];
							if (next !== prev || key === "value") hostPatchProp(el, key, prev, next, namespace, parentComponent);
						}
					}
				}
				if (patchFlag & 1) {
					if (n1.children !== n2.children) hostSetElementText(el, n2.children);
				}
			} else if (!optimized && dynamicChildren == null) patchProps(el, oldProps, newProps, parentComponent, namespace);
			if ((vnodeHook = newProps.onVnodeUpdated) || dirs) queuePostRenderEffect(() => {
				vnodeHook && invokeVNodeHook(vnodeHook, parentComponent, n2, n1);
				dirs && invokeDirectiveHook(n2, n1, parentComponent, "updated");
			}, parentSuspense);
		};
		const patchBlockChildren = (oldChildren, newChildren, fallbackContainer, parentComponent, parentSuspense, namespace, slotScopeIds) => {
			for (let i = 0; i < newChildren.length; i++) {
				const oldVNode = oldChildren[i];
				const newVNode = newChildren[i];
				const oldEl = oldVNode.el || resolveAsyncComponentPlaceholder(oldVNode);
				const container = oldEl && (oldVNode.type === Fragment || !isSameVNodeType(oldVNode, newVNode) || oldVNode.shapeFlag & 198) ? hostParentNode(oldEl) : fallbackContainer;
				patch(oldVNode, newVNode, container, null, parentComponent, parentSuspense, namespace, slotScopeIds, true);
			}
		};
		const patchProps = (el, oldProps, newProps, parentComponent, namespace) => {
			if (oldProps !== newProps) {
				if (oldProps !== EMPTY_OBJ) {
					for (const key in oldProps) if (!isReservedProp(key) && !(key in newProps)) hostPatchProp(el, key, oldProps[key], null, namespace, parentComponent);
				}
				for (const key in newProps) {
					if (isReservedProp(key)) continue;
					const next = newProps[key];
					const prev = oldProps[key];
					if (next !== prev && key !== "value") hostPatchProp(el, key, prev, next, namespace, parentComponent);
				}
				if ("value" in newProps) hostPatchProp(el, "value", oldProps.value, newProps.value, namespace);
			}
		};
		const processFragment = (n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			const fragmentStartAnchor = n2.el = n1 ? n1.el : hostCreateText("");
			const fragmentEndAnchor = n2.anchor = n1 ? n1.anchor : hostCreateText("");
			let { patchFlag, dynamicChildren, slotScopeIds: fragmentSlotScopeIds } = n2;
			if (fragmentSlotScopeIds) slotScopeIds = slotScopeIds ? slotScopeIds.concat(fragmentSlotScopeIds) : fragmentSlotScopeIds;
			if (n1 == null) {
				hostInsert(fragmentStartAnchor, container, anchor);
				hostInsert(fragmentEndAnchor, container, anchor);
				mountChildren(n2.children || [], container, fragmentEndAnchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
			} else if (patchFlag > 0 && patchFlag & 64 && dynamicChildren && n1.dynamicChildren && n1.dynamicChildren.length === dynamicChildren.length) {
				patchBlockChildren(n1.dynamicChildren, dynamicChildren, container, parentComponent, parentSuspense, namespace, slotScopeIds);
				if (n2.key != null || parentComponent && n2 === parentComponent.subTree) traverseStaticChildren(n1, n2, true);
			} else patchChildren(n1, n2, container, fragmentEndAnchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
		};
		const processComponent = (n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			n2.slotScopeIds = slotScopeIds;
			if (n1 == null) {
				if (n2.shapeFlag & 512) parentComponent.ctx.activate(n2, container, anchor, namespace, optimized);
				else mountComponent(n2, container, anchor, parentComponent, parentSuspense, namespace, optimized);
			} else updateComponent(n1, n2, optimized);
		};
		const mountComponent = (initialVNode, container, anchor, parentComponent, parentSuspense, namespace, optimized) => {
			const instance = initialVNode.component = createComponentInstance$1(initialVNode, parentComponent, parentSuspense);
			if (isKeepAlive(initialVNode)) instance.ctx.renderer = internals;
			setupComponent$1(instance, false, optimized);
			if (instance.asyncDep) {
				parentSuspense && parentSuspense.registerDep(instance, setupRenderEffect, optimized, namespace);
				if (!initialVNode.el) {
					const placeholder = instance.subTree = createVNode(Comment);
					processCommentNode(null, placeholder, container, anchor);
					initialVNode.placeholder = placeholder.el;
				}
			} else setupRenderEffect(instance, initialVNode, container, anchor, parentSuspense, namespace, optimized);
		};
		const updateComponent = (n1, n2, optimized) => {
			const instance = n2.component = n1.component;
			if (shouldUpdateComponent(n1, n2, optimized)) {
				if (instance.asyncDep && !instance.asyncResolved) {
					n2.el = n1.el;
					n2.placeholder = n1.placeholder;
					updateComponentPreRender(instance, n2, optimized);
					return;
				} else {
					instance.next = n2;
					instance.update();
				}
			} else {
				n2.el = n1.el;
				n2.placeholder = n1.placeholder;
				instance.vnode = n2;
			}
		};
		const setupRenderEffect = (instance, initialVNode, container, anchor, parentSuspense, namespace, optimized) => {
			const componentUpdateFn = () => {
				if (!instance.isMounted) {
					let vnodeHook;
					const { el, props } = initialVNode;
					const { bm, m, parent, root, type } = instance;
					const isAsyncWrapperVNode = isAsyncWrapper(initialVNode);
					toggleRecurse(instance, false);
					if (bm) invokeArrayFns(bm);
					if (!isAsyncWrapperVNode && (vnodeHook = props && props.onVnodeBeforeMount)) invokeVNodeHook(vnodeHook, parent, initialVNode);
					toggleRecurse(instance, true);
					if (el && hydrateNode) {
						const hydrateSubTree = () => {
							instance.subTree = renderComponentRoot$1(instance);
							hydrateNode(el, instance.subTree, instance, parentSuspense, null);
						};
						if (isAsyncWrapperVNode && type.__asyncHydrate) type.__asyncHydrate(el, instance, hydrateSubTree);
						else hydrateSubTree();
					} else {
						if (root.ce && root.ce._hasShadowRoot()) root.ce._injectChildStyle(type, instance.parent ? instance.parent.type : void 0);
						const subTree = instance.subTree = renderComponentRoot$1(instance);
						patch(null, subTree, container, anchor, instance, parentSuspense, namespace);
						initialVNode.el = subTree.el;
					}
					if (m) queuePostRenderEffect(m, parentSuspense);
					if (!isAsyncWrapperVNode && (vnodeHook = props && props.onVnodeMounted)) {
						const scopedInitialVNode = initialVNode;
						queuePostRenderEffect(() => invokeVNodeHook(vnodeHook, parent, scopedInitialVNode), parentSuspense);
					}
					if (initialVNode.shapeFlag & 256 || parent && isAsyncWrapper(parent.vnode) && parent.vnode.shapeFlag & 256) instance.a && queuePostRenderEffect(instance.a, parentSuspense);
					instance.isMounted = true;
					initialVNode = container = anchor = null;
				} else {
					let { next, bu, u, parent, vnode } = instance;
					{
						const unresolvedAsyncRoot = locateUnresolvedAsyncRoot(instance);
						if (unresolvedAsyncRoot) {
							if (next) {
								next.el = vnode.el;
								updateComponentPreRender(instance, next, optimized);
							}
							unresolvedAsyncRoot.asyncDep.then(() => {
								const retry = () => {
									if (instance.job.flags & 8) return;
									if (parentSuspense && parentSuspense.pendingBranch) queuePostRenderEffect(retry, parentSuspense);
									else update();
								};
								retry.flags = 48;
								queuePostRenderEffect(retry, parentSuspense);
							});
							return;
						}
					}
					let originNext = next;
					let vnodeHook;
					toggleRecurse(instance, false);
					if (next) {
						next.el = vnode.el;
						updateComponentPreRender(instance, next, optimized);
					} else next = vnode;
					if (bu) invokeArrayFns(bu);
					if (vnodeHook = next.props && next.props.onVnodeBeforeUpdate) invokeVNodeHook(vnodeHook, parent, next, vnode);
					toggleRecurse(instance, true);
					const nextTree = renderComponentRoot$1(instance);
					const prevTree = instance.subTree;
					instance.subTree = nextTree;
					patch(prevTree, nextTree, hostParentNode(prevTree.el || resolveAsyncComponentPlaceholder(prevTree)), getNextHostNode(prevTree), instance, parentSuspense, namespace);
					next.el = nextTree.el;
					if (originNext === null) updateHOCHostEl(instance, nextTree.el);
					if (u) queuePostRenderEffect(u, parentSuspense);
					if (vnodeHook = next.props && next.props.onVnodeUpdated) queuePostRenderEffect(() => invokeVNodeHook(vnodeHook, parent, next, vnode), parentSuspense);
				}
			};
			instance.scope.on();
			const effect = instance.effect = new ReactiveEffect(componentUpdateFn);
			instance.scope.off();
			const update = instance.update = effect.run.bind(effect);
			const job = instance.job = effect.runIfDirty.bind(effect);
			job.i = instance;
			job.id = instance.uid;
			effect.scheduler = () => queueJob(job);
			toggleRecurse(instance, true);
			update();
		};
		const updateComponentPreRender = (instance, nextVNode, optimized) => {
			nextVNode.component = instance;
			const prevProps = instance.vnode.props;
			instance.vnode = nextVNode;
			instance.next = null;
			updateProps(instance, nextVNode.props, prevProps, optimized);
			updateSlots(instance, nextVNode.children, optimized);
			pauseTracking();
			flushPreFlushCbs(instance);
			resetTracking();
		};
		const patchChildren = (n1, n2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized = false) => {
			const c1 = n1 && n1.children;
			const prevShapeFlag = n1 ? n1.shapeFlag : 0;
			const c2 = n2.children;
			const { patchFlag, shapeFlag } = n2;
			if (patchFlag > 0) {
				if (patchFlag & 128) {
					patchKeyedChildren(c1, c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
					return;
				} else if (patchFlag & 256) {
					patchUnkeyedChildren(c1, c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
					return;
				}
			}
			if (shapeFlag & 8) {
				if (prevShapeFlag & 16) unmountChildren(c1, parentComponent, parentSuspense);
				if (c2 !== c1) hostSetElementText(container, c2);
			} else if (prevShapeFlag & 16) {
				if (shapeFlag & 16) patchKeyedChildren(c1, c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				else unmountChildren(c1, parentComponent, parentSuspense, true);
			} else {
				if (prevShapeFlag & 8) hostSetElementText(container, "");
				if (shapeFlag & 16) mountChildren(c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
			}
		};
		const patchUnkeyedChildren = (c1, c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			c1 = c1 || EMPTY_ARR;
			c2 = c2 || EMPTY_ARR;
			const oldLength = c1.length;
			const newLength = c2.length;
			const commonLength = Math.min(oldLength, newLength);
			let i = 0;
			for (; i < commonLength; i++) {
				const nextChild = c2[i] = optimized ? cloneIfMounted(c2[i]) : normalizeVNode$1(c2[i]);
				patch(c1[i], nextChild, container, null, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
			}
			if (oldLength > newLength) unmountChildren(c1, parentComponent, parentSuspense, true, false, commonLength);
			else mountChildren(c2, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized, commonLength);
		};
		const patchKeyedChildren = (c1, c2, container, parentAnchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized) => {
			let i = 0;
			const l2 = c2.length;
			let e1 = c1.length - 1;
			let e2 = l2 - 1;
			while (i <= e1 && i <= e2) {
				const n1 = c1[i];
				const n2 = c2[i] = optimized ? cloneIfMounted(c2[i]) : normalizeVNode$1(c2[i]);
				if (isSameVNodeType(n1, n2)) patch(n1, n2, container, null, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				else break;
				i++;
			}
			while (i <= e1 && i <= e2) {
				const n1 = c1[e1];
				const n2 = c2[e2] = optimized ? cloneIfMounted(c2[e2]) : normalizeVNode$1(c2[e2]);
				if (isSameVNodeType(n1, n2)) patch(n1, n2, container, null, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
				else break;
				e1--;
				e2--;
			}
			if (i > e1) {
				if (i <= e2) {
					const nextPos = e2 + 1;
					const anchor = nextPos < l2 ? c2[nextPos].el : parentAnchor;
					while (i <= e2) {
						patch(null, c2[i] = optimized ? cloneIfMounted(c2[i]) : normalizeVNode$1(c2[i]), container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
						i++;
					}
				}
			} else if (i > e2) while (i <= e1) {
				unmount(c1[i], parentComponent, parentSuspense, true);
				i++;
			}
			else {
				const s1 = i;
				const s2 = i;
				const keyToNewIndexMap = /* @__PURE__ */ new Map();
				for (i = s2; i <= e2; i++) {
					const nextChild = c2[i] = optimized ? cloneIfMounted(c2[i]) : normalizeVNode$1(c2[i]);
					if (nextChild.key != null) keyToNewIndexMap.set(nextChild.key, i);
				}
				let j;
				let patched = 0;
				const toBePatched = e2 - s2 + 1;
				let moved = false;
				let maxNewIndexSoFar = 0;
				const newIndexToOldIndexMap = new Array(toBePatched);
				for (i = 0; i < toBePatched; i++) newIndexToOldIndexMap[i] = 0;
				for (i = s1; i <= e1; i++) {
					const prevChild = c1[i];
					if (patched >= toBePatched) {
						unmount(prevChild, parentComponent, parentSuspense, true);
						continue;
					}
					let newIndex;
					if (prevChild.key != null) newIndex = keyToNewIndexMap.get(prevChild.key);
					else for (j = s2; j <= e2; j++) if (newIndexToOldIndexMap[j - s2] === 0 && isSameVNodeType(prevChild, c2[j])) {
						newIndex = j;
						break;
					}
					if (newIndex === void 0) unmount(prevChild, parentComponent, parentSuspense, true);
					else {
						newIndexToOldIndexMap[newIndex - s2] = i + 1;
						if (newIndex >= maxNewIndexSoFar) maxNewIndexSoFar = newIndex;
						else moved = true;
						patch(prevChild, c2[newIndex], container, null, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
						patched++;
					}
				}
				const increasingNewIndexSequence = moved ? getSequence(newIndexToOldIndexMap) : EMPTY_ARR;
				j = increasingNewIndexSequence.length - 1;
				for (i = toBePatched - 1; i >= 0; i--) {
					const nextIndex = s2 + i;
					const nextChild = c2[nextIndex];
					const anchorVNode = c2[nextIndex + 1];
					const anchor = nextIndex + 1 < l2 ? anchorVNode.el || resolveAsyncComponentPlaceholder(anchorVNode) : parentAnchor;
					if (newIndexToOldIndexMap[i] === 0) patch(null, nextChild, container, anchor, parentComponent, parentSuspense, namespace, slotScopeIds, optimized);
					else if (moved) {
						if (j < 0 || i !== increasingNewIndexSequence[j]) move(nextChild, container, anchor, 2);
						else j--;
					}
				}
			}
		};
		const move = (vnode, container, anchor, moveType, parentSuspense = null) => {
			const { el, type, transition, children, shapeFlag } = vnode;
			if (shapeFlag & 6) {
				move(vnode.component.subTree, container, anchor, moveType);
				return;
			}
			if (shapeFlag & 128) {
				vnode.suspense.move(container, anchor, moveType);
				return;
			}
			if (shapeFlag & 64) {
				type.move(vnode, container, anchor, internals);
				return;
			}
			if (type === Fragment) {
				hostInsert(el, container, anchor);
				for (let i = 0; i < children.length; i++) move(children[i], container, anchor, moveType);
				hostInsert(vnode.anchor, container, anchor);
				return;
			}
			if (type === Static) {
				moveStaticNode(vnode, container, anchor);
				return;
			}
			if (moveType !== 2 && shapeFlag & 1 && transition) {
				if (moveType === 0) {
					if (transition.persisted && !el[leaveCbKey]) hostInsert(el, container, anchor);
					else {
						transition.beforeEnter(el);
						hostInsert(el, container, anchor);
						queuePostRenderEffect(() => transition.enter(el), parentSuspense);
					}
				} else {
					const { leave, delayLeave, afterLeave } = transition;
					const remove2 = () => {
						if (vnode.ctx.isUnmounted) hostRemove(el);
						else hostInsert(el, container, anchor);
					};
					const performLeave = () => {
						const wasLeaving = el._isLeaving || !!el[leaveCbKey];
						if (el._isLeaving) el[leaveCbKey](true);
						if (transition.persisted && !wasLeaving) remove2();
						else leave(el, () => {
							remove2();
							afterLeave && afterLeave();
						});
					};
					if (delayLeave) delayLeave(el, remove2, performLeave);
					else performLeave();
				}
			} else hostInsert(el, container, anchor);
		};
		const unmount = (vnode, parentComponent, parentSuspense, doRemove = false, optimized = false) => {
			const { type, props, ref, children, dynamicChildren, shapeFlag, patchFlag, dirs, cacheIndex, memo } = vnode;
			if (patchFlag === -2 || dynamicChildren && dynamicChildren.hasOnce) optimized = false;
			if (ref != null) {
				pauseTracking();
				setRef(ref, null, parentSuspense, vnode, true);
				resetTracking();
			}
			if (cacheIndex != null && (!vnode.ctx || vnode.ctx === parentComponent)) parentComponent.renderCache[cacheIndex] = void 0;
			if (shapeFlag & 256 && parentComponent.ctx.deactivate(vnode)) return;
			const shouldInvokeDirs = shapeFlag & 1 && dirs;
			const shouldInvokeVnodeHook = !isAsyncWrapper(vnode);
			let vnodeHook;
			if (shouldInvokeVnodeHook && (vnodeHook = props && props.onVnodeBeforeUnmount)) invokeVNodeHook(vnodeHook, parentComponent, vnode);
			if (shapeFlag & 6) unmountComponent(vnode.component, parentSuspense, doRemove);
			else {
				if (shapeFlag & 128) {
					vnode.suspense.unmount(parentSuspense, doRemove);
					return;
				}
				if (shouldInvokeDirs) invokeDirectiveHook(vnode, null, parentComponent, "beforeUnmount");
				if (shapeFlag & 64) vnode.type.remove(vnode, parentComponent, parentSuspense, internals, doRemove);
				else if (dynamicChildren && !dynamicChildren.hasOnce && (type !== Fragment || patchFlag > 0 && patchFlag & 64)) unmountChildren(dynamicChildren, parentComponent, parentSuspense, false, true);
				else if (type === Fragment && patchFlag & 384 || !optimized && shapeFlag & 16) unmountChildren(children, parentComponent, parentSuspense);
				if (doRemove) remove(vnode);
			}
			const shouldInvalidateMemo = memo != null && cacheIndex == null;
			if (shouldInvokeVnodeHook && (vnodeHook = props && props.onVnodeUnmounted) || shouldInvokeDirs || shouldInvalidateMemo) queuePostRenderEffect(() => {
				vnodeHook && invokeVNodeHook(vnodeHook, parentComponent, vnode);
				shouldInvokeDirs && invokeDirectiveHook(vnode, null, parentComponent, "unmounted");
				if (shouldInvalidateMemo) vnode.el = null;
			}, parentSuspense);
		};
		const remove = (vnode) => {
			const { type, el, anchor, transition } = vnode;
			const isFragment = type === Fragment;
			if (isFragment && !transition) {
				removeFragment(el, anchor);
				return;
			}
			if (type === Static) {
				removeStaticNode(vnode);
				if (transition && !transition.persisted && transition.afterLeave) transition.afterLeave();
				return;
			}
			const leavingNode = isFragment ? getTransitionRoot(vnode) : vnode;
			const performRemove = () => {
				if (isFragment) {
					if (hostParentNode(el)) removeFragment(el, anchor);
				} else hostRemove(el);
				if (transition && !transition.persisted && transition.afterLeave) transition.afterLeave();
			};
			if (leavingNode && leavingNode.shapeFlag & 1 && transition && !transition.persisted) {
				const { leave, delayLeave } = transition;
				const leavingEl = leavingNode.el;
				const performLeave = () => leave(leavingEl, performRemove);
				if (delayLeave) delayLeave(leavingEl, performRemove, performLeave);
				else performLeave();
			} else performRemove();
		};
		const removeFragment = (cur, end) => {
			let next;
			while (cur !== end) {
				next = hostNextSibling(cur);
				hostRemove(cur);
				cur = next;
			}
			hostRemove(end);
		};
		const unmountComponent = (instance, parentSuspense, doRemove) => {
			const { bum, scope, job, subTree, um, m, a } = instance;
			invalidateMount(m);
			invalidateMount(a);
			if (bum) invokeArrayFns(bum);
			scope.stop();
			if (job) {
				job.flags |= 8;
				unmount(subTree, instance, parentSuspense, doRemove);
			} else if (subTree) {
				subTree.transition = instance.vnode.transition;
				unmount(subTree, instance, parentSuspense, doRemove);
			}
			if (um) queuePostRenderEffect(um, parentSuspense);
			const markUnmounted = () => {
				instance.isUnmounted = true;
			};
			markUnmounted.flags = 16;
			queuePostRenderEffect(markUnmounted, parentSuspense);
		};
		const unmountChildren = (children, parentComponent, parentSuspense, doRemove = false, optimized = false, start = 0) => {
			for (let i = start; i < children.length; i++) unmount(children[i], parentComponent, parentSuspense, doRemove, optimized);
		};
		const getNextHostNode = (vnode) => {
			if (vnode.shapeFlag & 6) return getNextHostNode(vnode.component.subTree);
			if (vnode.shapeFlag & 128) return vnode.suspense.next();
			const el = hostNextSibling(vnode.anchor || vnode.el);
			const teleportEnd = el && el[TeleportEndKey];
			return teleportEnd ? hostNextSibling(teleportEnd) : el;
		};
		const render = (vnode, container, namespace) => {
			flushOnAppMount(() => {
				if (vnode == null) {
					if (container._vnode) unmount(container._vnode, null, null, true);
				} else patch(container._vnode || null, vnode, container, null, null, null, namespace);
				container._vnode = vnode;
			}, vnode && container._vnode ? void 0 : vnode && vnode.component ? vnode.component.uid : getNextUid());
		};
		const internals = {
			p: patch,
			um: unmount,
			m: move,
			r: remove,
			mt: mountComponent,
			mc: mountChildren,
			pc: patchChildren,
			pbc: patchBlockChildren,
			n: getNextHostNode,
			o: options
		};
		let hydrate;
		let hydrateNode;
		if (createHydrationFns) [hydrate, hydrateNode] = createHydrationFns(internals);
		return {
			render,
			hydrate,
			createApp: createAppAPI(render, hydrate)
		};
	}
	function resolveChildrenNamespace({ type, props }, currentNamespace) {
		return currentNamespace === "svg" && type === "foreignObject" || currentNamespace === "mathml" && type === "annotation-xml" && props && props.encoding && props.encoding.includes("html") ? void 0 : currentNamespace;
	}
	function toggleRecurse({ effect, job }, allowed) {
		if (allowed) {
			effect.flags |= 32;
			job.flags |= 4;
		} else {
			effect.flags &= -33;
			job.flags &= -5;
		}
	}
	function needTransition(parentSuspense, transition) {
		return (!parentSuspense || parentSuspense && !parentSuspense.pendingBranch) && transition && !transition.persisted;
	}
	function traverseStaticChildren(n1, n2, shallow = false) {
		const ch1 = n1.children;
		const ch2 = n2.children;
		if (isArray(ch1) && isArray(ch2)) for (let i = 0; i < ch1.length; i++) {
			const c1 = ch1[i];
			let c2 = ch2[i];
			if (c2.shapeFlag & 1 && !c2.dynamicChildren) {
				if (c2.patchFlag <= 0 || c2.patchFlag === 32) {
					c2 = ch2[i] = cloneIfMounted(ch2[i]);
					c2.el = c1.el;
				}
				if (!shallow && c2.patchFlag !== -2) traverseStaticChildren(c1, c2);
			}
			if (c2.type === Text) {
				if (c2.patchFlag === -1) c2 = ch2[i] = cloneIfMounted(c2);
				c2.el = c1.el;
			}
			if (c2.type === Comment && !c2.el) c2.el = c1.el;
		}
	}
	function getSequence(arr) {
		const p = arr.slice();
		const result = [0];
		let i, j, u, v, c;
		const len = arr.length;
		for (i = 0; i < len; i++) {
			const arrI = arr[i];
			if (arrI !== 0) {
				j = result[result.length - 1];
				if (arr[j] < arrI) {
					p[i] = j;
					result.push(i);
					continue;
				}
				u = 0;
				v = result.length - 1;
				while (u < v) {
					c = u + v >> 1;
					if (arr[result[c]] < arrI) u = c + 1;
					else v = c;
				}
				if (arrI < arr[result[u]]) {
					if (u > 0) p[i] = result[u - 1];
					result[u] = i;
				}
			}
		}
		u = result.length;
		v = result[u - 1];
		while (u-- > 0) {
			result[u] = v;
			v = p[v];
		}
		return result;
	}
	function locateUnresolvedAsyncRoot(instance) {
		const subComponent = instance.subTree.component;
		if (subComponent) {
			if (subComponent.asyncDep && !subComponent.asyncResolved) return subComponent;
			else return locateUnresolvedAsyncRoot(subComponent);
		}
	}
	function invalidateMount(hooks) {
		if (hooks) for (let i = 0; i < hooks.length; i++) hooks[i].flags |= 8;
	}
	function resolveAsyncComponentPlaceholder(anchorVnode) {
		if (anchorVnode.placeholder) return anchorVnode.placeholder;
		const instance = anchorVnode.component;
		if (instance) return resolveAsyncComponentPlaceholder(instance.subTree);
		const suspense = anchorVnode.suspense;
		if (suspense && suspense.activeBranch) return resolveAsyncComponentPlaceholder(suspense.activeBranch);
		return null;
	}
	var isSuspense = (type) => type.__isSuspense;
	var deferredEnterKey = /* @__PURE__ */ Symbol("_deferredEnter");
	function queueEffectWithSuspense(fn, suspense) {
		if (suspense && suspense.pendingBranch) {
			if (isArray(fn)) suspense.effects.push(...fn);
			else suspense.effects.push(fn);
		} else queuePostFlushCb(fn);
	}
	var Fragment = /* @__PURE__ */ Symbol.for("v-fgt");
	var Text = /* @__PURE__ */ Symbol.for("v-txt");
	var Comment = /* @__PURE__ */ Symbol.for("v-cmt");
	var Static = /* @__PURE__ */ Symbol.for("v-stc");
	var blockStack = [];
	var currentBlock = null;
	function openBlock(disableTracking = false) {
		blockStack.push(currentBlock = disableTracking ? null : []);
	}
	function closeBlock() {
		blockStack.pop();
		currentBlock = blockStack[blockStack.length - 1] || null;
	}
	var isBlockTreeEnabled = 1;
	function setBlockTracking(value, inVOnce = false) {
		isBlockTreeEnabled += value;
		if (value < 0 && currentBlock && inVOnce) currentBlock.hasOnce = true;
	}
	function setupBlock(vnode) {
		vnode.dynamicChildren = isBlockTreeEnabled > 0 ? currentBlock || EMPTY_ARR : null;
		closeBlock();
		if (isBlockTreeEnabled > 0 && currentBlock) currentBlock.push(vnode);
		return vnode;
	}
	function createBlock(type, props, children, patchFlag, dynamicProps) {
		return setupBlock(createVNode(type, props, children, patchFlag, dynamicProps, true));
	}
	function isVNode$2(value) {
		return value ? value.__v_isVNode === true : false;
	}
	function isSameVNodeType(n1, n2) {
		return n1.type === n2.type && n1.key === n2.key;
	}
	var normalizeKey = ({ key }) => key != null ? key : null;
	var normalizeRef = ({ ref, ref_key, ref_for }) => {
		if (typeof ref === "number") ref = "" + ref;
		return ref != null ? isString(ref) || /* @__PURE__ */ isRef(ref) || isFunction(ref) ? {
			i: currentRenderingInstance,
			r: ref,
			k: ref_key,
			f: !!ref_for
		} : ref : null;
	};
	function createBaseVNode(type, props = null, children = null, patchFlag = 0, dynamicProps = null, shapeFlag = type === Fragment ? 0 : 1, isBlockNode = false, needFullChildrenNormalization = false) {
		const vnode = {
			__v_isVNode: true,
			__v_skip: true,
			type,
			props,
			key: props && normalizeKey(props),
			ref: props && normalizeRef(props),
			scopeId: currentScopeId,
			slotScopeIds: null,
			children,
			component: null,
			suspense: null,
			ssContent: null,
			ssFallback: null,
			dirs: null,
			transition: null,
			el: null,
			anchor: null,
			target: null,
			targetStart: null,
			targetAnchor: null,
			staticCount: 0,
			shapeFlag,
			patchFlag,
			dynamicProps,
			dynamicChildren: null,
			appContext: null,
			ctx: currentRenderingInstance
		};
		if (needFullChildrenNormalization) {
			normalizeChildren(vnode, children);
			if (shapeFlag & 128) type.normalize(vnode);
		} else if (children) vnode.shapeFlag |= isString(children) ? 8 : 16;
		if (isBlockTreeEnabled > 0 && !isBlockNode && currentBlock && (vnode.patchFlag > 0 || shapeFlag & 6) && vnode.patchFlag !== 32) currentBlock.push(vnode);
		return vnode;
	}
	var createVNode = _createVNode;
	function _createVNode(type, props = null, children = null, patchFlag = 0, dynamicProps = null, isBlockNode = false) {
		if (!type || type === NULL_DYNAMIC_COMPONENT) type = Comment;
		if (isVNode$2(type)) {
			const cloned = cloneVNode(type, props, true);
			if (children) normalizeChildren(cloned, children);
			if (isBlockTreeEnabled > 0 && !isBlockNode && currentBlock) {
				if (cloned.shapeFlag & 6) currentBlock[currentBlock.indexOf(type)] = cloned;
				else currentBlock.push(cloned);
			}
			cloned.patchFlag = -2;
			return cloned;
		}
		if (isClassComponent(type)) type = type.__vccOpts;
		if (props) {
			props = guardReactiveProps(props);
			let { class: klass, style } = props;
			if (klass && !isString(klass)) props.class = normalizeClass(klass);
			if (isObject$1(style)) {
				if (/* @__PURE__ */ isProxy(style) && !isArray(style)) style = extend({}, style);
				props.style = normalizeStyle(style);
			}
		}
		const shapeFlag = isString(type) ? 1 : isSuspense(type) ? 128 : isTeleport(type) ? 64 : isObject$1(type) ? 4 : isFunction(type) ? 2 : 0;
		return createBaseVNode(type, props, children, patchFlag, dynamicProps, shapeFlag, isBlockNode, true);
	}
	function guardReactiveProps(props) {
		if (!props) return null;
		if (/* @__PURE__ */ isProxy(props)) return extend({}, props);
		return isInternalObject(props) ? extend({}, props[rawAttrsKey] || props) : props;
	}
	function cloneVNode(vnode, extraProps, mergeRef = false, cloneTransition = false) {
		const { props, ref, patchFlag, children, transition } = vnode;
		const mergedProps = extraProps ? mergeProps(props || {}, extraProps) : props;
		const cloned = {
			__v_isVNode: true,
			__v_skip: true,
			type: vnode.type,
			props: mergedProps,
			key: mergedProps && normalizeKey(mergedProps),
			ref: extraProps && extraProps.ref ? mergeRef && ref ? isArray(ref) ? ref.concat(normalizeRef(extraProps)) : [ref, normalizeRef(extraProps)] : normalizeRef(extraProps) : ref,
			scopeId: vnode.scopeId,
			slotScopeIds: vnode.slotScopeIds,
			children,
			target: vnode.target,
			targetStart: vnode.targetStart,
			targetAnchor: vnode.targetAnchor,
			staticCount: vnode.staticCount,
			shapeFlag: vnode.shapeFlag,
			patchFlag: extraProps && vnode.type !== Fragment ? patchFlag === -1 ? 16 : patchFlag | 16 : patchFlag,
			dynamicProps: vnode.dynamicProps,
			dynamicChildren: vnode.dynamicChildren,
			appContext: vnode.appContext,
			dirs: vnode.dirs,
			transition,
			component: vnode.component,
			suspense: vnode.suspense,
			ssContent: vnode.ssContent && cloneVNode(vnode.ssContent),
			ssFallback: vnode.ssFallback && cloneVNode(vnode.ssFallback),
			placeholder: vnode.placeholder,
			el: vnode.el,
			anchor: vnode.anchor,
			ctx: vnode.ctx,
			ce: vnode.ce,
			cacheIndex: vnode.cacheIndex
		};
		if (transition && cloneTransition) setTransitionHooks(cloned, transition.clone(cloned));
		return cloned;
	}
	function createTextVNode(text = " ", flag = 0) {
		return createVNode(Text, null, text, flag);
	}
	function normalizeVNode$1(child) {
		if (child == null || typeof child === "boolean") return createVNode(Comment);
		else if (isArray(child)) return createVNode(Fragment, null, child.slice());
		else if (isVNode$2(child)) return cloneIfMounted(child);
		else return createVNode(Text, null, String(child));
	}
	function cloneIfMounted(child) {
		return child.el === null && child.patchFlag !== -1 || child.memo ? child : cloneVNode(child);
	}
	function normalizeChildren(vnode, children) {
		let type = 0;
		const { shapeFlag } = vnode;
		if (children == null) children = null;
		else if (isArray(children)) type = 16;
		else if (typeof children === "object") {
			if (shapeFlag & 65) {
				const slot = children.default;
				if (slot) {
					slot._c && (slot._d = false);
					normalizeChildren(vnode, slot());
					slot._c && (slot._d = true);
				}
				return;
			} else {
				type = 32;
				const slotFlag = children._;
				if (!slotFlag && !isInternalObject(children)) children._ctx = currentRenderingInstance;
				else if (slotFlag === 3 && currentRenderingInstance) {
					if (currentRenderingInstance.slots._ === 1) children._ = 1;
					else {
						children._ = 2;
						vnode.patchFlag |= 1024;
					}
				}
			}
		} else if (isFunction(children)) {
			if (shapeFlag & 65) {
				normalizeChildren(vnode, { default: children });
				return;
			}
			children = {
				default: children,
				_ctx: currentRenderingInstance
			};
			type = 32;
		} else {
			children = String(children);
			if (shapeFlag & 64) {
				type = 16;
				children = [createTextVNode(children)];
			} else type = 8;
		}
		vnode.children = children;
		vnode.shapeFlag |= type;
	}
	function mergeProps(...args) {
		const ret = {};
		for (let i = 0; i < args.length; i++) {
			const toMerge = args[i];
			for (const key in toMerge) if (key === "class") {
				if (ret.class !== toMerge.class) ret.class = normalizeClass([ret.class, toMerge.class]);
			} else if (key === "style") ret.style = normalizeStyle([ret.style, toMerge.style]);
			else if (isOn(key)) {
				const existing = ret[key];
				const incoming = toMerge[key];
				if (incoming && existing !== incoming && !(isArray(existing) && existing.includes(incoming))) ret[key] = existing ? [].concat(existing, incoming) : incoming;
				else if (incoming == null && existing == null && !isModelListener(key)) ret[key] = incoming;
			} else if (key !== "") ret[key] = toMerge[key];
		}
		return ret;
	}
	function invokeVNodeHook(hook, instance, vnode, prevVNode = null) {
		callWithAsyncErrorHandling(hook, instance, 7, [vnode, prevVNode]);
	}
	var emptyAppContext = /* @__PURE__ */ createAppContext();
	var uid$2 = 0;
	function getNextUid() {
		return uid$2;
	}
	function createComponentInstance$1(vnode, parent, suspense) {
		const type = vnode.type;
		const appContext = (parent ? parent.appContext : vnode.appContext) || emptyAppContext;
		const instance = {
			uid: uid$2++,
			vnode,
			type,
			parent,
			appContext,
			root: null,
			next: null,
			subTree: null,
			effect: null,
			update: null,
			job: null,
			scope: new EffectScope(true),
			render: null,
			proxy: null,
			exposed: null,
			exposeProxy: null,
			withProxy: null,
			provides: parent ? parent.provides : Object.create(appContext.provides),
			ids: parent ? parent.ids : [
				"",
				0,
				0
			],
			accessCache: null,
			renderCache: [],
			components: null,
			directives: null,
			propsOptions: normalizePropsOptions(type, appContext),
			emitsOptions: normalizeEmitsOptions(type, appContext),
			emit: null,
			emitted: null,
			propsDefaults: EMPTY_OBJ,
			inheritAttrs: type.inheritAttrs,
			ctx: EMPTY_OBJ,
			data: EMPTY_OBJ,
			props: EMPTY_OBJ,
			attrs: EMPTY_OBJ,
			slots: EMPTY_OBJ,
			refs: EMPTY_OBJ,
			setupState: EMPTY_OBJ,
			setupContext: null,
			suspense,
			suspenseId: suspense ? suspense.pendingId : 0,
			asyncDep: null,
			asyncResolved: false,
			isMounted: false,
			isUnmounted: false,
			isDeactivated: false,
			bc: null,
			c: null,
			bm: null,
			m: null,
			bu: null,
			u: null,
			um: null,
			bum: null,
			da: null,
			a: null,
			rtg: null,
			rtc: null,
			ec: null,
			sp: null
		};
		instance.ctx = { _: instance };
		instance.root = parent ? parent.root : instance;
		instance.emit = emit.bind(null, instance);
		if (vnode.ce) vnode.ce(instance);
		return instance;
	}
	var currentInstance = null;
	var getCurrentInstance = () => currentInstance || currentRenderingInstance;
	var internalSetCurrentInstance;
	var setInSSRSetupState;
	{
		const g = getGlobalThis();
		const registerGlobalSetter = (key, setter) => {
			let setters;
			if (!(setters = g[key])) setters = g[key] = [];
			setters.push(setter);
			return (v) => {
				if (setters.length > 1) setters.forEach((set) => set(v));
				else setters[0](v);
			};
		};
		internalSetCurrentInstance = registerGlobalSetter(`__VUE_INSTANCE_SETTERS__`, (v) => currentInstance = v);
		setInSSRSetupState = registerGlobalSetter(`__VUE_SSR_SETTERS__`, (v) => isInSSRComponentSetup = v);
	}
	var setCurrentInstance = (instance) => {
		const prev = currentInstance;
		internalSetCurrentInstance(instance);
		instance.scope.on();
		return () => {
			instance.scope.off();
			internalSetCurrentInstance(prev);
		};
	};
	var unsetCurrentInstance = () => {
		currentInstance && currentInstance.scope.off();
		internalSetCurrentInstance(null);
	};
	function isStatefulComponent(instance) {
		return instance.vnode.shapeFlag & 4;
	}
	var isInSSRComponentSetup = false;
	function setupComponent$1(instance, isSSR = false, optimized = false) {
		isSSR && setInSSRSetupState(isSSR);
		const { props, children } = instance.vnode;
		const isStateful = isStatefulComponent(instance);
		initProps(instance, props, isStateful, isSSR);
		initSlots(instance, children, optimized || isSSR);
		const setupResult = isStateful ? setupStatefulComponent(instance, isSSR) : void 0;
		isSSR && setInSSRSetupState(false);
		return setupResult;
	}
	function setupStatefulComponent(instance, isSSR) {
		const Component = instance.type;
		instance.accessCache = /* @__PURE__ */ Object.create(null);
		instance.proxy = new Proxy(instance.ctx, PublicInstanceProxyHandlers);
		const { setup } = Component;
		if (setup) {
			pauseTracking();
			const setupContext = instance.setupContext = setup.length > 1 ? createSetupContext(instance) : null;
			const reset = setCurrentInstance(instance);
			const setupResult = callWithErrorHandling(setup, instance, 0, [instance.props, setupContext]);
			const isAsyncSetup = isPromise(setupResult);
			resetTracking();
			reset();
			if ((isAsyncSetup || instance.sp) && !isAsyncWrapper(instance)) markAsyncBoundary(instance);
			if (isAsyncSetup) {
				setupResult.then(unsetCurrentInstance, unsetCurrentInstance);
				if (isSSR) return setupResult.then((resolvedResult) => {
					setInSSRSetupState(true);
					try {
						handleSetupResult(instance, resolvedResult, isSSR);
					} finally {
						setInSSRSetupState(false);
					}
				}).catch((e) => {
					handleError(e, instance, 0, void 0, true);
					instance.ssrRender = (_, push) => push("<!---->");
				});
				else instance.asyncDep = setupResult;
			} else handleSetupResult(instance, setupResult, isSSR);
		} else finishComponentSetup(instance, isSSR);
	}
	function handleSetupResult(instance, setupResult, isSSR) {
		if (isFunction(setupResult)) {
			if (instance.type.__ssrInlineRender) instance.ssrRender = setupResult;
			else instance.render = setupResult;
		} else if (isObject$1(setupResult)) instance.setupState = proxyRefs(setupResult);
		finishComponentSetup(instance, isSSR);
	}
	var compile;
	var installWithProxy;
	function finishComponentSetup(instance, isSSR, skipOptions) {
		const Component = instance.type;
		if (!instance.render) {
			if (!isSSR && compile && !Component.render) {
				const template = Component.template || resolveMergedOptions(instance).template;
				if (template) {
					const { isCustomElement, compilerOptions } = instance.appContext.config;
					const { delimiters, compilerOptions: componentCompilerOptions } = Component;
					Component.render = compile(template, extend(extend({
						isCustomElement,
						delimiters
					}, compilerOptions), componentCompilerOptions));
				}
			}
			instance.render = Component.render || NOOP;
			if (installWithProxy) installWithProxy(instance);
		}
		{
			const reset = setCurrentInstance(instance);
			pauseTracking();
			try {
				applyOptions(instance);
			} finally {
				resetTracking();
				reset();
			}
		}
	}
	var rawAttrsKey = /* @__PURE__ */ Symbol();
	var attrsProxyHandlers = { get(target, key) {
		track(target, "get", "");
		return key === rawAttrsKey ? target : target[key];
	} };
	function createSetupContext(instance) {
		const expose = (exposed) => {
			instance.exposed = exposed || {};
		};
		return {
			attrs: new Proxy(instance.attrs, attrsProxyHandlers),
			slots: instance.slots,
			emit: instance.emit,
			expose
		};
	}
	function getComponentPublicInstance(instance) {
		if (instance.exposed) return instance.exposeProxy || (instance.exposeProxy = new Proxy(proxyRefs(markRaw(instance.exposed)), {
			get(target, key) {
				if (key in target) return target[key];
				else if (key in publicPropertiesMap) return publicPropertiesMap[key](instance);
			},
			has(target, key) {
				return key in target || key in publicPropertiesMap;
			}
		}));
		else return instance.proxy;
	}
	function isClassComponent(value) {
		return isFunction(value) && "__vccOpts" in value;
	}
	var computed = (getterOrOptions, debugOptions) => {
		return /* @__PURE__ */ computed$1(getterOrOptions, debugOptions, isInSSRComponentSetup);
	};
	function h(type, propsOrChildren, children) {
		try {
			setBlockTracking(-1);
			const l = arguments.length;
			if (l === 2) {
				if (isObject$1(propsOrChildren) && !isArray(propsOrChildren)) {
					if (isVNode$2(propsOrChildren)) return createVNode(type, null, [propsOrChildren]);
					return createVNode(type, propsOrChildren);
				} else return createVNode(type, null, propsOrChildren);
			} else {
				if (l > 3) children = Array.prototype.slice.call(arguments, 2);
				else if (l === 3 && isVNode$2(children)) children = [children];
				return createVNode(type, propsOrChildren, children);
			}
		} finally {
			setBlockTracking(1);
		}
	}
	var version = "3.5.47";
	var warn = NOOP;
	var ssrUtils = {
		createComponentInstance: createComponentInstance$1,
		setupComponent: setupComponent$1,
		renderComponentRoot: renderComponentRoot$1,
		setCurrentRenderingInstance: setCurrentRenderingInstance$1,
		isVNode: isVNode$2,
		normalizeVNode: normalizeVNode$1,
		getComponentPublicInstance,
		ensureValidVNode: ensureValidVNode$1,
		pushWarningContext: pushWarningContext$1,
		popWarningContext: popWarningContext$1
	};
	// node_modules/@vue/runtime-dom/dist/runtime-dom.esm-bundler.js
	/**
	* @vue/runtime-dom v3.5.47
	* (c) 2018-present Yuxi (Evan) You and Vue contributors
	* @license MIT
	**/
	var policy = void 0;
	var tt = typeof window !== "undefined" && window.trustedTypes;
	if (tt) try {
		policy = /* @__PURE__ */ tt.createPolicy("vue", { createHTML: (val) => val });
	} catch (e) {}
	var unsafeToTrustedHTML = policy ? (val) => policy.createHTML(val) : (val) => val;
	var svgNS = "http://www.w3.org/2000/svg";
	var mathmlNS = "http://www.w3.org/1998/Math/MathML";
	var doc = typeof document !== "undefined" ? document : null;
	var templateContainer = doc && /* @__PURE__ */ doc.createElement("template");
	var nodeOps = {
		insert: (child, parent, anchor) => {
			parent.insertBefore(child, anchor || null);
		},
		remove: (child) => {
			const parent = child.parentNode;
			if (parent) parent.removeChild(child);
		},
		createElement: (tag, namespace, is, props) => {
			const el = namespace === "svg" ? doc.createElementNS(svgNS, tag) : namespace === "mathml" ? doc.createElementNS(mathmlNS, tag) : is ? doc.createElement(tag, { is }) : doc.createElement(tag);
			if (tag === "select" && props && props.multiple != null) el.setAttribute("multiple", props.multiple);
			return el;
		},
		createText: (text) => doc.createTextNode(text),
		createComment: (text) => doc.createComment(text),
		setText: (node, text) => {
			node.nodeValue = text;
		},
		setElementText: (el, text) => {
			el.textContent = text;
		},
		parentNode: (node) => node.parentNode,
		nextSibling: (node) => node.nextSibling,
		querySelector: (selector) => doc.querySelector(selector),
		setScopeId(el, id) {
			el.setAttribute(id, "");
		},
		insertStaticContent(content, parent, anchor, namespace, start, end) {
			const before = anchor ? anchor.previousSibling : parent.lastChild;
			if (start && (start === end || start.nextSibling)) while (true) {
				parent.insertBefore(start.cloneNode(true), anchor);
				if (start === end || !(start = start.nextSibling)) break;
			}
			else {
				templateContainer.innerHTML = unsafeToTrustedHTML(namespace === "svg" ? `<svg>${content}</svg>` : namespace === "mathml" ? `<math>${content}</math>` : content);
				const template = templateContainer.content;
				if (namespace === "svg" || namespace === "mathml") {
					const wrapper = template.firstChild;
					while (wrapper.firstChild) template.appendChild(wrapper.firstChild);
					template.removeChild(wrapper);
				}
				parent.insertBefore(template, anchor);
			}
			return [before ? before.nextSibling : parent.firstChild, anchor ? anchor.previousSibling : parent.lastChild];
		}
	};
	var vtcKey = /* @__PURE__ */ Symbol("_vtc");
	function patchClass(el, value, isSVG) {
		const transitionClasses = el[vtcKey];
		if (transitionClasses) value = (value ? [value, ...transitionClasses] : [...transitionClasses]).join(" ");
		if (value == null) el.removeAttribute("class");
		else if (isSVG) el.setAttribute("class", value);
		else el.className = value;
	}
	var vShowOriginalDisplay = /* @__PURE__ */ Symbol("_vod");
	var vShowHidden = /* @__PURE__ */ Symbol("_vsh");
	var vShow = {
		name: "show",
		beforeMount(el, { value }, { transition }) {
			el[vShowOriginalDisplay] = el.style.display === "none" ? "" : el.style.display;
			if (transition && value) transition.beforeEnter(el);
			else setDisplay(el, value);
		},
		mounted(el, { value }, { transition }) {
			if (transition && value) transition.enter(el);
		},
		updated(el, { value, oldValue }, { transition }) {
			if (!value === !oldValue) return;
			if (transition) {
				if (value) {
					transition.beforeEnter(el);
					setDisplay(el, true);
					transition.enter(el);
				} else transition.leave(el, () => {
					setDisplay(el, false);
				});
			} else setDisplay(el, value);
		},
		beforeUnmount(el, { value }) {
			setDisplay(el, value);
		}
	};
	function setDisplay(el, value) {
		el.style.display = value ? el[vShowOriginalDisplay] : "none";
		el[vShowHidden] = !value;
	}
	function initVShowForSSR() {
		vShow.getSSRProps = ({ value }) => {
			if (!value) return { style: { display: "none" } };
		};
	}
	var CSS_VAR_TEXT = /* @__PURE__ */ Symbol("");
	var displayRE = /(?:^|;)\s*display\s*:/;
	function patchStyle(el, prev, next) {
		const style = el.style;
		const isCssString = isString(next);
		let hasControlledDisplay = false;
		if (next && !isCssString) {
			if (prev) {
				if (!isString(prev)) {
					for (const key in prev) if (next[key] == null) setStyle(style, key, "");
				} else for (const prevStyle of prev.split(";")) {
					const key = prevStyle.slice(0, prevStyle.indexOf(":")).trim();
					if (next[key] == null) setStyle(style, key, "");
				}
			}
			for (const key in next) {
				if (key === "display") hasControlledDisplay = true;
				const value = next[key];
				if (value != null) {
					if (!shouldPreserveTextareaResizeStyle(el, key, !isString(prev) && prev ? prev[key] : void 0, value)) setStyle(style, key, value);
				} else setStyle(style, key, "");
			}
		} else if (isCssString) {
			if (prev !== next) {
				const cssVarText = style[CSS_VAR_TEXT];
				if (cssVarText) next += ";" + cssVarText;
				style.cssText = next;
				hasControlledDisplay = displayRE.test(next);
			}
		} else if (prev) el.removeAttribute("style");
		if (vShowOriginalDisplay in el) {
			if (!isCssString || prev !== next) el[vShowOriginalDisplay] = hasControlledDisplay ? style.display : "";
			if (el[vShowHidden]) style.display = "none";
		}
	}
	var importantRE = /\s*!important$/;
	function setStyle(style, name, val) {
		if (isArray(val)) val.forEach((v) => setStyle(style, name, v));
		else {
			if (val == null) val = "";
			if (name.startsWith("--")) {
				if (importantRE.test(val)) style.setProperty(name, val.replace(importantRE, ""), "important");
				else style.setProperty(name, val);
			} else {
				const prefixed = autoPrefix(style, name);
				if (importantRE.test(val)) style.setProperty(hyphenate(prefixed), val.replace(importantRE, ""), "important");
				else style[prefixed] = val;
			}
		}
	}
	var prefixes = [
		"Webkit",
		"Moz",
		"ms"
	];
	var prefixCache = {};
	function autoPrefix(style, rawName) {
		const cached = prefixCache[rawName];
		if (cached) return cached;
		let name = camelize(rawName);
		if (name !== "filter" && name in style) return prefixCache[rawName] = name;
		name = capitalize(name);
		for (let i = 0; i < prefixes.length; i++) {
			const prefixed = prefixes[i] + name;
			if (prefixed in style) return prefixCache[rawName] = prefixed;
		}
		return rawName;
	}
	function shouldPreserveTextareaResizeStyle(el, key, prev, next) {
		return el.tagName === "TEXTAREA" && (key === "width" || key === "height") && isString(next) && prev === next;
	}
	var xlinkNS = "http://www.w3.org/1999/xlink";
	function patchAttr(el, key, value, isSVG, instance, isBoolean = isSpecialBooleanAttr(key)) {
		if (isSVG && key.startsWith("xlink:")) {
			if (value == null) el.removeAttributeNS(xlinkNS, key.slice(6, key.length));
			else el.setAttributeNS(xlinkNS, key, value);
		} else if (value == null || isBoolean && !includeBooleanAttr(value)) el.removeAttribute(key);
		else el.setAttribute(key, isBoolean ? "" : isSymbol$1(value) ? String(value) : value);
	}
	function patchDOMProp(el, key, value, parentComponent, attrName) {
		if (key === "innerHTML" || key === "textContent") {
			if (value != null) el[key] = key === "innerHTML" ? unsafeToTrustedHTML(value) : value;
			return;
		}
		const tag = el.tagName;
		if (key === "value" && tag !== "PROGRESS" && !tag.includes("-")) {
			const oldValue = tag === "OPTION" ? el.getAttribute("value") || "" : el.value;
			const newValue = value == null ? el.type === "checkbox" ? "on" : "" : String(value);
			if (oldValue !== newValue || !("_value" in el)) el.value = newValue;
			if (value == null) el.removeAttribute(key);
			el._value = value;
			return;
		}
		let needRemove = false;
		if (value === "" || value == null) {
			const type = typeof el[key];
			if (type === "boolean") value = includeBooleanAttr(value);
			else if (value == null && type === "string") {
				value = "";
				needRemove = true;
			} else if (type === "number") {
				value = 0;
				needRemove = true;
			}
		}
		try {
			el[key] = value;
		} catch (e) {}
		needRemove && el.removeAttribute(attrName || key);
	}
	function addEventListener(el, event, handler, options) {
		el.addEventListener(event, handler, options);
	}
	function removeEventListener(el, event, handler, options) {
		el.removeEventListener(event, handler, options);
	}
	var veiKey = /* @__PURE__ */ Symbol("_vei");
	function patchEvent(el, rawName, prevValue, nextValue, instance = null) {
		const invokers = el[veiKey] || (el[veiKey] = {});
		const existingInvoker = invokers[rawName];
		if (nextValue && existingInvoker) existingInvoker.value = nextValue;
		else {
			const [name, options] = parseName(rawName);
			if (nextValue) addEventListener(el, name, invokers[rawName] = createInvoker(nextValue, instance), options);
			else if (existingInvoker) {
				removeEventListener(el, name, existingInvoker, options);
				invokers[rawName] = void 0;
			}
		}
	}
	var optionsModifierRE = /(Once|Passive|Capture)$/;
	var optionsModifierEventRE = /^on:?(?:Once|Passive|Capture)$/;
	function parseName(name) {
		let options;
		let m;
		while ((m = name.match(optionsModifierRE)) && !optionsModifierEventRE.test(name)) {
			if (!options) options = {};
			name = name.slice(0, name.length - m[1].length);
			options[m[1].toLowerCase()] = true;
		}
		return [name[2] === ":" ? name.slice(3) : hyphenate(name.slice(2)), options];
	}
	var cachedNow = 0;
	var p = /* @__PURE__ */ Promise.resolve();
	var getNow = () => cachedNow || (p.then(() => cachedNow = 0), cachedNow = Date.now());
	function createInvoker(initialValue, instance) {
		const invoker = (e) => {
			if (!e._vts) e._vts = Date.now();
			else if (e._vts <= invoker.attached) return;
			const value = invoker.value;
			if (isArray(value)) {
				const originalStop = e.stopImmediatePropagation;
				e.stopImmediatePropagation = () => {
					originalStop.call(e);
					e._stopped = true;
				};
				const handlers = value.slice();
				const args = [e];
				for (let i = 0; i < handlers.length; i++) {
					if (e._stopped) break;
					const handler = handlers[i];
					if (handler) callWithAsyncErrorHandling(handler, instance, 5, args);
				}
			} else callWithAsyncErrorHandling(value, instance, 5, [e]);
		};
		invoker.value = initialValue;
		invoker.attached = getNow();
		return invoker;
	}
	var isNativeOn = (key) => key.charCodeAt(0) === 111 && key.charCodeAt(1) === 110 && key.charCodeAt(2) > 96 && key.charCodeAt(2) < 123;
	var patchProp = (el, key, prevValue, nextValue, namespace, parentComponent) => {
		const isSVG = namespace === "svg";
		if (key === "class") patchClass(el, nextValue, isSVG);
		else if (key === "style") patchStyle(el, prevValue, nextValue);
		else if (isOn(key)) {
			if (!isModelListener(key)) patchEvent(el, key, prevValue, nextValue, parentComponent);
		} else if (key[0] === "." ? (key = key.slice(1), true) : key[0] === "^" ? (key = key.slice(1), false) : shouldSetAsProp(el, key, nextValue, isSVG)) {
			patchDOMProp(el, key, nextValue);
			if (!el.tagName.includes("-") && (key === "value" || key === "checked" || key === "selected")) patchAttr(el, key, nextValue, isSVG, parentComponent, key !== "value");
		} else if (el._isVueCE && (shouldSetAsPropForVueCE(el, key) || el._def.__asyncLoader && (/[A-Z]/.test(key) || !isString(nextValue)))) patchDOMProp(el, camelize(key), nextValue, parentComponent, key);
		else {
			if (key === "true-value") el._trueValue = nextValue;
			else if (key === "false-value") el._falseValue = nextValue;
			patchAttr(el, key, nextValue, isSVG);
		}
	};
	function shouldSetAsProp(el, key, value, isSVG) {
		if (isSVG) {
			if (key === "innerHTML" || key === "textContent") return true;
			if (key in el && isNativeOn(key) && isFunction(value)) return true;
			return false;
		}
		if (key === "spellcheck" || key === "draggable" || key === "translate" || key === "autocorrect") return false;
		if (key === "sandbox" && el.tagName === "IFRAME") return false;
		if (key === "form") return false;
		if (key === "list" && el.tagName === "INPUT") return false;
		if (key === "type" && el.tagName === "TEXTAREA") return false;
		if (key === "width" || key === "height") {
			const tag = el.tagName;
			if (tag === "IMG" || tag === "VIDEO" || tag === "CANVAS" || tag === "SOURCE") return false;
		}
		if (isNativeOn(key) && isString(value)) return false;
		return key in el;
	}
	function shouldSetAsPropForVueCE(el, key) {
		const props = el._def.props;
		if (!props) return false;
		const camelKey = camelize(key);
		return Array.isArray(props) ? props.some((prop) => camelize(prop) === camelKey) : Object.keys(props).some((prop) => camelize(prop) === camelKey);
	}
	var getModelAssigner = (vnode) => {
		const fn = vnode.props["onUpdate:modelValue"] || false;
		return isArray(fn) ? (value) => invokeArrayFns(fn, value) : fn;
	};
	function onCompositionStart(e) {
		e.target.composing = true;
	}
	function onCompositionEnd(e) {
		const target = e.target;
		if (target.composing) {
			target.composing = false;
			target.dispatchEvent(new Event("input"));
		}
	}
	var assignKey = /* @__PURE__ */ Symbol("_assign");
	var initialValueKey = /* @__PURE__ */ Symbol("_initialValue");
	function castValue(value, trim, number) {
		if (trim) value = value.trim();
		if (number) value = looseToNumber(value);
		return value;
	}
	var vModelText = {
		created(el, { modifiers: { lazy, trim, number } }, vnode) {
			if (el.parentNode) {
				if (el.type === "text") el[initialValueKey] = el.defaultValue.replace(/[\r\n]/g, "");
				else if (el.type === "textarea") el[initialValueKey] = el.defaultValue.replace(/\r\n?/g, "\n");
			}
			el[assignKey] = getModelAssigner(vnode);
			const castToNumber = number || vnode.props && vnode.props.type === "number";
			addEventListener(el, lazy ? "change" : "input", (e) => {
				if (e.target.composing) return;
				el[assignKey](castValue(el.value, trim, castToNumber));
			});
			if (trim || castToNumber) addEventListener(el, "change", () => {
				el.value = castValue(el.value, trim, castToNumber);
			});
			if (!lazy) {
				addEventListener(el, "compositionstart", onCompositionStart);
				addEventListener(el, "compositionend", onCompositionEnd);
				addEventListener(el, "change", onCompositionEnd);
			}
		},
		mounted(el, { value, modifiers: { trim, number } }) {
			const newValue = value == null ? "" : value;
			const initialValue = el[initialValueKey];
			delete el[initialValueKey];
			if (initialValue !== void 0 && (el.type === "text" || el.type === "textarea") && el.value !== initialValue) el[assignKey](castValue(el.value, trim, number));
			else el.value = newValue;
		},
		beforeUpdate(el, { value, oldValue, modifiers: { lazy, trim, number } }, vnode) {
			el[assignKey] = getModelAssigner(vnode);
			if (el.composing) return;
			const elValue = (number || el.type === "number") && !/^0\d/.test(el.value) ? looseToNumber(el.value) : el.value;
			const newValue = value == null ? "" : value;
			if (elValue === newValue) return;
			const rootNode = el.getRootNode();
			if ((rootNode instanceof Document || rootNode instanceof ShadowRoot) && rootNode.activeElement === el && el.type !== "range") {
				if (lazy && value === oldValue) return;
				if (trim && el.value.trim() === newValue) return;
			}
			el.value = newValue;
		}
	};
	var vModelCheckbox = {
		deep: true,
		created(el, _, vnode) {
			el[assignKey] = getModelAssigner(vnode);
			addEventListener(el, "change", () => {
				const modelValue = el._modelValue;
				const elementValue = getValue(el);
				const checked = el.checked;
				const assign = el[assignKey];
				if (isArray(modelValue)) {
					const index = looseIndexOf(modelValue, elementValue);
					const found = index !== -1;
					if (checked && !found) assign(modelValue.concat(elementValue));
					else if (!checked && found) {
						const filtered = [...modelValue];
						filtered.splice(index, 1);
						assign(filtered);
					}
				} else if (isSet(modelValue)) {
					const cloned = new Set(modelValue);
					if (checked) cloned.add(elementValue);
					else cloned.delete(elementValue);
					assign(cloned);
				} else assign(getCheckboxValue(el, checked));
			});
		},
		mounted: setChecked,
		beforeUpdate(el, binding, vnode) {
			el[assignKey] = getModelAssigner(vnode);
			setChecked(el, binding, vnode);
		}
	};
	function setChecked(el, { value, oldValue }, vnode) {
		el._modelValue = value;
		let checked;
		if (isArray(value)) checked = looseIndexOf(value, vnode.props.value) > -1;
		else if (isSet(value)) checked = value.has(vnode.props.value);
		else {
			if (value === oldValue) return;
			checked = looseEqual(value, getCheckboxValue(el, true));
		}
		if (el.checked !== checked) el.checked = checked;
	}
	var vModelRadio = {
		created(el, { value }, vnode) {
			el.checked = looseEqual(value, vnode.props.value);
			el[assignKey] = getModelAssigner(vnode);
			addEventListener(el, "change", () => {
				el[assignKey](getValue(el));
			});
		},
		beforeUpdate(el, { value, oldValue }, vnode) {
			el[assignKey] = getModelAssigner(vnode);
			if (value !== oldValue) el.checked = looseEqual(value, vnode.props.value);
		}
	};
	var vModelSelect = {
		deep: true,
		created(el, { value, modifiers: { number } }, vnode) {
			el._modelValue = value;
			addEventListener(el, "change", () => {
				const selectedVal = Array.prototype.filter.call(el.options, (o) => o.selected).map((o) => number ? looseToNumber(getValue(o)) : getValue(o));
				const multiple = el.multiple;
				const assignedValue = multiple ? isSet(el._modelValue) ? new Set(selectedVal) : selectedVal : selectedVal[0];
				const pending = el._pendingValue = [multiple, multiple ? isArray(assignedValue) ? selectedVal.slice() : selectedVal : assignedValue];
				try {
					el[assignKey](assignedValue);
				} finally {
					nextTick(() => {
						if (el._pendingValue === pending) el._pendingValue = void 0;
					});
				}
			});
			el[assignKey] = getModelAssigner(vnode);
		},
		mounted(el, { value, modifiers: { number } }) {
			setSelected(el, value, number);
		},
		beforeUpdate(el, { value }, vnode) {
			el._modelValue = value;
			el[assignKey] = getModelAssigner(vnode);
		},
		updated(el, { value, modifiers: { number } }) {
			const pending = el._pendingValue;
			el._pendingValue = void 0;
			if (!pending || pending[0] !== el.multiple || !isSameSelectValue(value, pending[1], pending[0])) setSelected(el, value, number);
		}
	};
	function isSameSelectValue(value, assignedValue, multiple) {
		if (!multiple) return looseEqual(value, assignedValue);
		if (isArray(value)) return looseEqual(value, assignedValue);
		if (isSet(value)) {
			if (value.size !== assignedValue.length) return false;
			for (const item of assignedValue) if (!value.has(item)) return false;
			return true;
		}
		return false;
	}
	function setSelected(el, value, number = false) {
		const isMultiple = el.multiple;
		const isArrayValue = isArray(value);
		if (isMultiple && !isArrayValue && !isSet(value)) return;
		for (let i = 0, l = el.options.length; i < l; i++) {
			const option = el.options[i];
			const optionValue = getValue(option);
			if (isMultiple) {
				if (isArrayValue) {
					const optionType = typeof optionValue;
					if (optionType === "string" || optionType === "number") option.selected = value.some((v) => String(v) === String(optionValue));
					else option.selected = looseIndexOf(value, optionValue) > -1;
				} else option.selected = value.has(optionValue) || number && typeof optionValue === "string" && value.has(looseToNumber(optionValue));
			} else if (looseEqual(getValue(option), value)) {
				if (el.selectedIndex !== i) el.selectedIndex = i;
				return;
			}
		}
		if (!isMultiple && el.selectedIndex !== -1) el.selectedIndex = -1;
	}
	function getValue(el) {
		return "_value" in el ? el._value : el.value;
	}
	function getCheckboxValue(el, checked) {
		const key = checked ? "_trueValue" : "_falseValue";
		return key in el ? el[key] : checked;
	}
	var vModelDynamic = {
		created(el, binding, vnode) {
			callModelHook(el, binding, vnode, null, "created");
		},
		mounted(el, binding, vnode) {
			callModelHook(el, binding, vnode, null, "mounted");
		},
		beforeUpdate(el, binding, vnode, prevVNode) {
			callModelHook(el, binding, vnode, prevVNode, "beforeUpdate");
		},
		updated(el, binding, vnode, prevVNode) {
			callModelHook(el, binding, vnode, prevVNode, "updated");
		}
	};
	function resolveDynamicModel(tagName, type) {
		switch (tagName) {
			case "SELECT": return vModelSelect;
			case "TEXTAREA": return vModelText;
			default: switch (type) {
				case "checkbox": return vModelCheckbox;
				case "radio": return vModelRadio;
				default: return vModelText;
			}
		}
	}
	function callModelHook(el, binding, vnode, prevVNode, hook) {
		const fn = resolveDynamicModel(el.tagName, vnode.props && vnode.props.type)[hook];
		fn && fn(el, binding, vnode, prevVNode);
	}
	function initVModelForSSR() {
		vModelText.getSSRProps = ({ value }) => ({ value });
		vModelRadio.getSSRProps = ({ value }, vnode) => {
			if (vnode.props && looseEqual(vnode.props.value, value)) return { checked: true };
		};
		vModelCheckbox.getSSRProps = ({ value }, vnode) => {
			if (isArray(value)) {
				if (vnode.props && looseIndexOf(value, vnode.props.value) > -1) return { checked: true };
			} else if (isSet(value)) {
				if (vnode.props && value.has(vnode.props.value)) return { checked: true };
			} else if (value) return { checked: true };
		};
		vModelDynamic.getSSRProps = (binding, vnode) => {
			if (typeof vnode.type !== "string") return;
			const modelToUse = resolveDynamicModel(vnode.type.toUpperCase(), vnode.props && vnode.props.type);
			if (modelToUse.getSSRProps) return modelToUse.getSSRProps(binding, vnode);
		};
	}
	var rendererOptions = /* @__PURE__ */ extend({ patchProp }, nodeOps);
	var renderer;
	var enabledHydration = false;
	function ensureRenderer() {
		return renderer || (renderer = createRenderer(rendererOptions));
	}
	function ensureHydrationRenderer() {
		renderer = enabledHydration ? renderer : createHydrationRenderer(rendererOptions);
		enabledHydration = true;
		return renderer;
	}
	var createApp = ((...args) => {
		const app = ensureRenderer().createApp(...args);
		const { mount } = app;
		app.mount = (containerOrSelector) => {
			const container = normalizeContainer(containerOrSelector);
			if (!container) return;
			const component = app._component;
			if (!isFunction(component) && !component.render && !component.template) component.template = container.innerHTML;
			if (container.nodeType === 1) container.textContent = "";
			const proxy = mount(container, false, resolveRootNamespace(container));
			if (container instanceof Element) {
				container.removeAttribute("v-cloak");
				container.setAttribute("data-v-app", "");
			}
			return proxy;
		};
		return app;
	});
	var createSSRApp = ((...args) => {
		const app = ensureHydrationRenderer().createApp(...args);
		const { mount } = app;
		app.mount = (containerOrSelector) => {
			const container = normalizeContainer(containerOrSelector);
			if (container) return mount(container, true, resolveRootNamespace(container));
		};
		return app;
	});
	function resolveRootNamespace(container) {
		if (container instanceof SVGElement) return "svg";
		if (typeof MathMLElement === "function" && container instanceof MathMLElement) return "mathml";
	}
	function normalizeContainer(container) {
		if (isString(container)) return document.querySelector(container);
		return container;
	}
	var ssrDirectiveInitialized = false;
	var initDirectivesForSSR = () => {
		if (!ssrDirectiveInitialized) {
			ssrDirectiveInitialized = true;
			initVModelForSSR();
			initVShowForSSR();
		}
	};
	// node_modules/@vue/server-renderer/dist/server-renderer.esm-bundler.js
	/**
	* @vue/server-renderer v3.5.47
	* (c) 2018-present Yuxi (Evan) You and Vue contributors
	* @license MIT
	**/
	var shouldIgnoreProp = /* @__PURE__ */ makeMap(`,key,ref,innerHTML,textContent,ref_key,ref_for`);
	function ssrRenderAttrs(props, tag) {
		let ret = "";
		for (let key in props) {
			if (shouldIgnoreProp(key) || isOn(key) || tag === "textarea" && key === "value" || key.startsWith(".")) continue;
			const value = props[key];
			if (key.startsWith("^")) key = key.slice(1);
			if (key === "class") ret += ` class="${ssrRenderClass(value)}"`;
			else if (key === "style") ret += ` style="${ssrRenderStyle(value)}"`;
			else if (key === "className") {
				if (value != null) ret += ` class="${escapeHtml(String(value))}"`;
			} else ret += ssrRenderDynamicAttr(key, value, tag);
		}
		return ret;
	}
	function ssrRenderDynamicAttr(key, value, tag) {
		if (!isRenderableAttrValue(value)) return ``;
		const attrKey = tag && (tag.indexOf("-") > 0 || isSVGTag(tag)) ? key : propsToAttrMap[key] || key.toLowerCase();
		if (isBooleanAttr(attrKey) || attrKey === "hidden" && (typeof value === "boolean" || typeof value === "number")) return includeBooleanAttr(value) ? ` ${attrKey}` : ``;
		else if (isSSRSafeAttrName(attrKey)) return value === "" ? ` ${attrKey}` : ` ${attrKey}="${escapeHtml(value)}"`;
		else {
			console.warn(`[@vue/server-renderer] Skipped rendering unsafe attribute name: ${attrKey}`);
			return ``;
		}
	}
	function ssrRenderAttr(key, value) {
		if (!isRenderableAttrValue(value)) return ``;
		return ` ${key}="${escapeHtml(value)}"`;
	}
	function ssrRenderClass(raw) {
		return escapeHtml(normalizeClass(raw));
	}
	function ssrRenderStyle(raw) {
		if (!raw) return "";
		if (isString(raw)) return escapeHtml(raw);
		return escapeHtml(stringifyStyle(normalizeStyle(ssrResetCssVars(raw))));
	}
	function ssrResetCssVars(raw) {
		if (!isArray(raw) && isObject$1(raw)) {
			const res = {};
			for (const key in raw) if (key.startsWith(":--")) res[key.slice(1)] = normalizeCssVarValue(raw[key]);
			else res[key] = raw[key];
			return res;
		}
		return raw;
	}
	function ssrRenderComponent(comp, props = null, children = null, parentComponent = null, slotScopeId) {
		return renderComponentVNode(createVNode(comp, props, children), parentComponent, slotScopeId);
	}
	var { ensureValidVNode } = ssrUtils;
	function ssrRenderSlot(slots, slotName, slotProps, fallbackRenderFn, push, parentComponent, slotScopeId) {
		push(`<!--[-->`);
		ssrRenderSlotInner(slots, slotName, slotProps, fallbackRenderFn, push, parentComponent, slotScopeId);
		push(`<!--]-->`);
	}
	function ssrRenderSlotInner(slots, slotName, slotProps, fallbackRenderFn, push, parentComponent, slotScopeId, transition) {
		const slotFn = slots[slotName];
		if (slotFn) {
			const slotBuffer = [];
			const bufferedPush = (item) => {
				slotBuffer.push(item);
			};
			const ret = slotFn(slotProps || {}, bufferedPush, parentComponent, slotScopeId ? " " + slotScopeId : "");
			if (isArray(ret)) {
				const validSlotContent = ensureValidVNode(ret);
				if (validSlotContent) renderVNodeChildren(push, validSlotContent, parentComponent, slotScopeId);
				else if (fallbackRenderFn) fallbackRenderFn();
				else if (transition) push(`<!---->`);
			} else {
				let isEmptySlot = true;
				if (transition) isEmptySlot = false;
				else for (let i = 0; i < slotBuffer.length; i++) if (!isComment(slotBuffer[i])) {
					isEmptySlot = false;
					break;
				}
				if (isEmptySlot) {
					if (fallbackRenderFn) fallbackRenderFn();
				} else {
					let start = 0;
					let end = slotBuffer.length;
					if (transition && slotBuffer[0] === "<!--[-->" && slotBuffer[end - 1] === "<!--]-->") {
						start++;
						end--;
					}
					if (start < end) for (let i = start; i < end; i++) push(slotBuffer[i]);
					else if (transition) push(`<!---->`);
				}
			}
		} else if (fallbackRenderFn) fallbackRenderFn();
		else if (transition) push(`<!---->`);
	}
	var commentTestRE = /^<!--[\s\S]*-->$/;
	var commentRE = /<!--[^]*?-->/gm;
	function isComment(item) {
		if (typeof item !== "string" || !commentTestRE.test(item)) return false;
		if (item.length <= 8) return true;
		return !item.replace(commentRE, "").trim();
	}
	function ssrRenderTeleport(parentPush, contentRenderFn, target, disabled, parentComponent) {
		parentPush("<!--teleport start-->");
		const context = parentComponent.appContext.provides[ssrContextKey];
		const teleportBuffers = context.__teleportBuffers || (context.__teleportBuffers = {});
		const targetBuffer = teleportBuffers[target] || (teleportBuffers[target] = []);
		const bufferIndex = targetBuffer.length;
		let teleportContent;
		if (disabled) {
			contentRenderFn(parentPush);
			teleportContent = `<!--teleport start anchor--><!--teleport anchor-->`;
		} else {
			const { getBuffer, push } = createBuffer();
			push(`<!--teleport start anchor-->`);
			contentRenderFn(push);
			push(`<!--teleport anchor-->`);
			teleportContent = getBuffer();
		}
		targetBuffer.splice(bufferIndex, 0, teleportContent);
		if (isPromise(teleportContent) || isArray(teleportContent) && teleportContent.hasAsync) targetBuffer.hasAsync = true;
		parentPush("<!--teleport end-->");
	}
	function ssrInterpolate(value) {
		return escapeHtml(toDisplayString(value));
	}
	function ssrRenderList(source, renderItem) {
		if (isArray(source) || isString(source)) for (let i = 0, l = source.length; i < l; i++) renderItem(source[i], i);
		else if (typeof source === "number") {
			if (!Number.isInteger(source) || source < 0) return;
			for (let i = 0; i < source; i++) renderItem(i + 1, i);
		} else if (isObject$1(source)) {
			if (source[Symbol.iterator]) {
				let i = 0;
				for (const item of source) renderItem(item, i++);
			} else {
				const keys = Object.keys(source);
				for (let i = 0, l = keys.length; i < l; i++) {
					const key = keys[i];
					renderItem(source[key], key, i);
				}
			}
		}
	}
	function ssrCompile(template, instance) {
		throw new Error(`On-the-fly template compilation is not supported in the ESM build of @vue/server-renderer. All templates must be pre-compiled into render functions.`);
	}
	var { createComponentInstance, setCurrentRenderingInstance, setupComponent, renderComponentRoot, normalizeVNode, pushWarningContext, popWarningContext } = ssrUtils;
	function createBuffer() {
		let appendable = false;
		const buffer = [];
		return {
			getBuffer() {
				return buffer;
			},
			push(item) {
				const isStringItem = isString(item);
				if (appendable && isStringItem) {
					buffer[buffer.length - 1] += item;
					return;
				}
				buffer.push(item);
				appendable = isStringItem;
				if (isPromise(item) || isArray(item) && item.hasAsync) buffer.hasAsync = true;
			}
		};
	}
	function renderComponentVNode(vnode, parentComponent = null, slotScopeId) {
		const instance = vnode.component = createComponentInstance(vnode, parentComponent, null);
		const res = setupComponent(instance, true);
		const hasAsyncSetup = isPromise(res);
		let prefetches = instance.sp;
		let p;
		if (hasAsyncSetup || prefetches) p = Promise.resolve(res).then(() => {
			if (hasAsyncSetup) prefetches = instance.sp;
			if (prefetches) try {
				return Promise.all(prefetches.map((prefetch) => prefetch.call(instance.proxy))).catch(NOOP);
			} catch {}
		}).then(() => renderComponentSubTree(instance, slotScopeId));
		else try {
			return renderComponentSubTree(instance, slotScopeId);
		} catch (err) {
			p = Promise.reject(err);
		}
		p.catch(NOOP);
		return p;
	}
	function renderComponentSubTree(instance, slotScopeId) {
		const comp = instance.type;
		const { getBuffer, push } = createBuffer();
		if (isFunction(comp)) {
			let root = renderComponentRoot(instance);
			if (!comp.props) {
				for (const key in instance.attrs) if (key.startsWith(`data-v-`)) (root.props || (root.props = {}))[key] = ``;
			}
			renderVNode(push, instance.subTree = root, instance, slotScopeId);
		} else {
			if ((!instance.render || instance.render === NOOP) && !instance.ssrRender && !comp.ssrRender && isString(comp.template)) comp.ssrRender = ssrCompile(comp.template);
			const ssrRender = instance.ssrRender || comp.ssrRender;
			if (ssrRender) {
				let attrs = instance.inheritAttrs !== false ? instance.attrs : void 0;
				let hasCloned = false;
				let cur = instance;
				while (true) {
					const scopeId = cur.vnode.scopeId;
					if (scopeId) {
						if (!hasCloned) {
							attrs = { ...attrs };
							hasCloned = true;
						}
						attrs[scopeId] = "";
					}
					const parent = cur.parent;
					if (parent && parent.subTree && parent.subTree === cur.vnode) cur = parent;
					else break;
				}
				if (slotScopeId) {
					if (!hasCloned) attrs = { ...attrs };
					const slotScopeIdList = slotScopeId.trim().split(" ");
					for (let i = 0; i < slotScopeIdList.length; i++) attrs[slotScopeIdList[i]] = "";
				}
				const prev = setCurrentRenderingInstance(instance);
				try {
					ssrRender(instance.proxy, push, instance, attrs, instance.props, instance.setupState, instance.data, instance.ctx);
				} catch (err) {
					handleError(err, instance, 1);
				} finally {
					setCurrentRenderingInstance(prev);
				}
			} else if (instance.render && instance.render !== NOOP) renderVNode(push, instance.subTree = renderComponentRoot(instance), instance, slotScopeId);
			else {
				warn(`Component ${comp.name || comp.__file || `<Anonymous>`} is missing template or render function.`);
				push(`<!---->`);
			}
		}
		return getBuffer();
	}
	function renderVNode(push, vnode, parentComponent, slotScopeId) {
		const { type, shapeFlag, children, dirs, props } = vnode;
		if (dirs) vnode.props = applySSRDirectives(vnode, props, dirs);
		switch (type) {
			case Text:
				push(escapeHtml(children));
				break;
			case Comment:
				push(children ? `<!--${escapeHtmlComment(children)}-->` : `<!---->`);
				break;
			case Static:
				push(children);
				break;
			case Fragment:
				if (vnode.slotScopeIds) slotScopeId = (slotScopeId ? slotScopeId + " " : "") + vnode.slotScopeIds.join(" ");
				push(`<!--[-->`);
				renderVNodeChildren(push, children, parentComponent, slotScopeId);
				push(`<!--]-->`);
				break;
			default: if (shapeFlag & 1) renderElementVNode(push, vnode, parentComponent, slotScopeId);
			else if (shapeFlag & 6) push(renderComponentVNode(vnode, parentComponent, slotScopeId));
			else if (shapeFlag & 64) renderTeleportVNode(push, vnode, parentComponent, slotScopeId);
			else if (shapeFlag & 128) renderVNode(push, vnode.ssContent, parentComponent, slotScopeId);
			else warn("[@vue/server-renderer] Invalid VNode type:", type, `(${typeof type})`);
		}
	}
	function renderVNodeChildren(push, children, parentComponent, slotScopeId) {
		for (let i = 0; i < children.length; i++) renderVNode(push, normalizeVNode(children[i]), parentComponent, slotScopeId);
	}
	function renderElementVNode(push, vnode, parentComponent, slotScopeId) {
		const tag = vnode.type;
		let { props, children, shapeFlag, scopeId } = vnode;
		let openTag = `<${tag}`;
		if (props) openTag += ssrRenderAttrs(props, tag);
		const renderedScopeIds = [];
		const appendScopeId = (id) => {
			if (id && (!props || !hasOwn$1(props, id)) && !renderedScopeIds.includes(id)) {
				openTag += ` ${id}`;
				renderedScopeIds.push(id);
			}
		};
		if (scopeId) appendScopeId(scopeId);
		let curParent = parentComponent;
		let curVnode = vnode;
		while (curParent && curVnode === curParent.subTree) {
			curVnode = curParent.vnode;
			if (curVnode.scopeId) appendScopeId(curVnode.scopeId);
			curParent = curParent.parent;
		}
		if (slotScopeId) {
			const slotScopeIdList = slotScopeId.trim().split(" ");
			for (let i = 0; i < slotScopeIdList.length; i++) appendScopeId(slotScopeIdList[i]);
		}
		push(openTag + `>`);
		if (!isVoidTag(tag)) {
			let hasChildrenOverride = false;
			if (props) {
				if (props.innerHTML != null) {
					hasChildrenOverride = true;
					push(String(props.innerHTML));
				} else if (props.textContent != null) {
					hasChildrenOverride = true;
					push(escapeHtml(props.textContent));
				} else if (tag === "textarea" && props.value != null) {
					hasChildrenOverride = true;
					push(escapeHtml(props.value));
				}
			}
			if (!hasChildrenOverride) {
				if (shapeFlag & 8) push(escapeHtml(children));
				else if (shapeFlag & 16) renderVNodeChildren(push, children, parentComponent, slotScopeId);
			}
			push(`</${tag}>`);
		}
	}
	function applySSRDirectives(vnode, rawProps, dirs) {
		const toMerge = [];
		for (let i = 0; i < dirs.length; i++) {
			const binding = dirs[i];
			const { dir: { getSSRProps } } = binding;
			if (getSSRProps) {
				const props = getSSRProps(binding, vnode);
				if (props) toMerge.push(props);
			}
		}
		return mergeProps(rawProps || {}, ...toMerge);
	}
	function renderTeleportVNode(push, vnode, parentComponent, slotScopeId) {
		const target = vnode.props && vnode.props.to;
		const disabled = vnode.props && vnode.props.disabled;
		if (!target) {
			if (!disabled) warn(`[@vue/server-renderer] Teleport is missing target prop.`);
			return [];
		}
		if (!isString(target)) {
			warn(`[@vue/server-renderer] Teleport target must be a query selector string.`);
			return [];
		}
		ssrRenderTeleport(push, (push2) => {
			renderVNodeChildren(push2, vnode.children, parentComponent, slotScopeId);
		}, target, disabled || disabled === "", parentComponent);
	}
	var { isVNode: isVNode$1 } = ssrUtils;
	function nestedUnrollBuffer(buffer, parentRet, startIndex) {
		if (!buffer.hasAsync) return parentRet + unrollBufferSync$1(buffer);
		let ret = parentRet;
		for (let i = startIndex; i < buffer.length; i += 1) {
			const item = buffer[i];
			if (isString(item)) {
				ret += item;
				continue;
			}
			if (isPromise(item)) return item.then((nestedItem) => {
				buffer[i] = nestedItem;
				return nestedUnrollBuffer(buffer, ret, i);
			});
			const result = nestedUnrollBuffer(item, ret, 0);
			if (isPromise(result)) return result.then((nestedItem) => {
				buffer[i] = nestedItem;
				return nestedUnrollBuffer(buffer, "", i);
			});
			ret = result;
		}
		return ret;
	}
	function unrollBuffer$1(buffer) {
		return nestedUnrollBuffer(buffer, "", 0);
	}
	function unrollBufferSync$1(buffer) {
		let ret = "";
		for (let i = 0; i < buffer.length; i++) {
			let item = buffer[i];
			if (isString(item)) ret += item;
			else ret += unrollBufferSync$1(item);
		}
		return ret;
	}
	async function renderToString(input, context = {}) {
		if (isVNode$1(input)) return renderToString(createApp({ render: () => input }), context);
		const vnode = createVNode(input._component, input._props);
		vnode.appContext = input._context;
		input.provide(ssrContextKey, context);
		let buffer;
		let result;
		try {
			buffer = await renderComponentVNode(vnode);
			result = await unrollBuffer$1(buffer);
			await resolveTeleports(context);
		} catch (err) {
			cleanupFailedRender(buffer, context);
			throw err;
		}
		stopWatchers(context);
		return result;
	}
	function stopWatchers(context, start = 0) {
		const handles = context.__watcherHandles;
		if (handles) for (let i = start; i < handles.length; i++) handles[i]();
	}
	function cleanupFailedRender(buffer, context) {
		const stopped = context.__watcherHandles ? context.__watcherHandles.length : 0;
		try {
			stopWatchers(context);
		} catch {}
		(async () => {
			if (buffer) await settleBuffer(buffer);
			for (const key in context.__teleportBuffers) await settleBuffer(context.__teleportBuffers[key]);
			stopWatchers(context, stopped);
		})().catch(NOOP);
	}
	async function settleBuffer(buffer) {
		if (!buffer.hasAsync) return;
		for (let item of buffer) try {
			if (isPromise(item)) item = await item;
			if (!isString(item)) await settleBuffer(item);
		} catch {}
	}
	async function resolveTeleports(context) {
		if (context.__teleportBuffers) {
			context.teleports = context.teleports || {};
			for (const key in context.__teleportBuffers) context.teleports[key] = await unrollBuffer$1(context.__teleportBuffers[key]);
		}
	}
	var { isVNode } = ssrUtils;
	initDirectivesForSSR();
	// src/Layout.vue
	var _sfc_main$2 = {
		__name: "Layout",
		__ssrInlineRender: true,
		props: { appName: String },
		setup(__props) {
			return (_ctx, _push, _parent, _attrs) => {
				_push(`<div${ssrRenderAttrs(mergeProps({ class: "shell" }, _attrs))}><header><a href="/" class="brand">${ssrInterpolate(__props.appName)}</a><nav><ul><li><a href="/">Home</a></li><li><a href="/todos">Todos</a></li><li><a href="/projects">Projects</a></li><li><a href="/reports">Reports</a></li><li><a href="/settings">Settings</a></li></ul></nav></header><main>`);
				ssrRenderSlot(_ctx.$slots, "default", {}, null, _push, _parent);
				_push(`</main><footer><p>${ssrInterpolate(__props.appName)} hosting probe</p></footer></div>`);
			};
		}
	};
	var _sfc_setup$2 = _sfc_main$2.setup;
	_sfc_main$2.setup = (props, ctx) => {
		const ssrContext = useSSRContext();
		(ssrContext.modules || (ssrContext.modules = /* @__PURE__ */ new Set())).add("src/Layout.vue");
		return _sfc_setup$2 ? _sfc_setup$2(props, ctx) : void 0;
	};
	// src/pages/Home.vue
	var Home_exports = /* @__PURE__ */ __exportAll({ default: () => _sfc_main$1 });
	var _sfc_main$1 = {
		__name: "Home",
		__ssrInlineRender: true,
		props: {
			appName: String,
			features: Array
		},
		setup(__props) {
			return (_ctx, _push, _parent, _attrs) => {
				_push(ssrRenderComponent(_sfc_main$2, mergeProps({ "app-name": __props.appName }, _attrs), {
					default: withCtx((_, _push, _parent, _scopeId) => {
						if (_push) {
							_push(`<section class="hero"${_scopeId}><h1${_scopeId}>Plan the week in one list</h1><p${_scopeId}>Todos, projects and reports for small teams.</p><a href="/register" class="button"${_scopeId}>Start free</a></section><section class="features"${_scopeId}><!--[-->`);
							ssrRenderList(__props.features, (feature) => {
								_push(`<article${_scopeId}><h2${_scopeId}>${ssrInterpolate(feature.title)}</h2><p${_scopeId}>${ssrInterpolate(feature.body)}</p><a href="/features"${_scopeId}>Learn more</a></article>`);
							});
							_push(`<!--]--></section>`);
						} else return [createVNode("section", { class: "hero" }, [
							createVNode("h1", null, "Plan the week in one list"),
							createVNode("p", null, "Todos, projects and reports for small teams."),
							createVNode("a", {
								href: "/register",
								class: "button"
							}, "Start free")
						]), createVNode("section", { class: "features" }, [(openBlock(true), createBlock(Fragment, null, renderList(__props.features, (feature) => {
							return openBlock(), createBlock("article", { key: feature.title }, [
								createVNode("h2", null, toDisplayString(feature.title), 1),
								createVNode("p", null, toDisplayString(feature.body), 1),
								createVNode("a", { href: "/features" }, "Learn more")
							]);
						}), 128))])];
					}),
					_: 1
				}, _parent));
			};
		}
	};
	var _sfc_setup$1 = _sfc_main$1.setup;
	_sfc_main$1.setup = (props, ctx) => {
		const ssrContext = useSSRContext();
		(ssrContext.modules || (ssrContext.modules = /* @__PURE__ */ new Set())).add("src/pages/Home.vue");
		return _sfc_setup$1 ? _sfc_setup$1(props, ctx) : void 0;
	};
	// src/pages/Todos/Index.vue
	var Index_exports = /* @__PURE__ */ __exportAll({ default: () => _sfc_main });
	var _sfc_main = {
		__name: "Index",
		__ssrInlineRender: true,
		props: {
			appName: String,
			auth: Object,
			todos: Array,
			pagination: Object,
			filters: Object
		},
		setup(__props) {
			const priorities = [
				"Low",
				"Normal",
				"High"
			];
			return (_ctx, _push, _parent, _attrs) => {
				_push(ssrRenderComponent(_sfc_main$2, mergeProps({ "app-name": __props.appName }, _attrs), {
					default: withCtx((_, _push, _parent, _scopeId) => {
						if (_push) {
							_push(`<h1${_scopeId}>Todos</h1><p${_scopeId}>Signed in as ${ssrInterpolate(__props.auth.email)}</p><form${_scopeId}><input type="search" name="search"${ssrRenderAttr("value", __props.filters.search)} aria-label="Search"${_scopeId}><select name="status"${ssrRenderAttr("value", __props.filters.status)} aria-label="Status"${_scopeId}><option value="all"${_scopeId}>All</option><option value="open"${_scopeId}>Open</option><option value="done"${_scopeId}>Done</option></select><button type="submit"${_scopeId}>Filter</button></form><table${_scopeId}><thead${_scopeId}><tr${_scopeId}><th${_scopeId}>Done</th><th${_scopeId}>Title</th><th${_scopeId}>Tags</th><th${_scopeId}>Assignee</th><th${_scopeId}>Due</th><th${_scopeId}>Priority</th><th${_scopeId}>Progress</th><th${_scopeId}>Actions</th></tr></thead><tbody${_scopeId}><!--[-->`);
							ssrRenderList(__props.todos, (todo) => {
								_push(`<tr class="${ssrRenderClass(todo.done ? "done" : void 0)}"${_scopeId}><td${_scopeId}><input type="checkbox"${includeBooleanAttr(todo.done) ? " checked" : ""} readonly${ssrRenderAttr("aria-label", `Done: ${todo.title}`)}${_scopeId}></td><td${_scopeId}><a${ssrRenderAttr("href", `/todos/${todo.id}`)}${_scopeId}>${ssrInterpolate(todo.title)}</a><p class="note"${_scopeId}>${ssrInterpolate(todo.note)}</p></td><td${_scopeId}><ul class="tags"${_scopeId}><!--[-->`);
								ssrRenderList(todo.tags, (tag) => {
									_push(`<li${_scopeId}><span${_scopeId}>${ssrInterpolate(tag)}</span></li>`);
								});
								_push(`<!--]--></ul></td><td${_scopeId}><span class="avatar"${_scopeId}>${ssrInterpolate(todo.assignee.slice(0, 2).toUpperCase())}</span><span${_scopeId}>${ssrInterpolate(todo.assignee)}</span></td><td${_scopeId}><time${ssrRenderAttr("datetime", todo.dueAt)}${_scopeId}>${ssrInterpolate(todo.dueAt.slice(0, 10))}</time></td><td${_scopeId}><span class="${ssrRenderClass(`priority p${todo.priority}`)}"${_scopeId}>${ssrInterpolate(priorities[todo.priority])}</span></td><td${_scopeId}><span class="progress"${_scopeId}><span style="${ssrRenderStyle({ width: `${todo.progress}%` })}"${_scopeId}></span></span></td><td${_scopeId}><button type="button"${_scopeId}>Edit</button><button type="button"${_scopeId}>Delete</button></td></tr>`);
							});
							_push(`<!--]--></tbody></table><nav aria-label="Pagination"${_scopeId}><a${ssrRenderAttr("href", `/todos?page=${__props.pagination.page - 1}`)}${_scopeId}>Previous</a><span${_scopeId}>Page ${ssrInterpolate(__props.pagination.page)} of ${ssrInterpolate(Math.ceil(__props.pagination.total / __props.pagination.perPage))}</span><a${ssrRenderAttr("href", `/todos?page=${__props.pagination.page + 1}`)}${_scopeId}>Next</a></nav>`);
						} else return [
							createVNode("h1", null, "Todos"),
							createVNode("p", null, "Signed in as " + toDisplayString(__props.auth.email), 1),
							createVNode("form", null, [
								createVNode("input", {
									type: "search",
									name: "search",
									value: __props.filters.search,
									"aria-label": "Search"
								}, null, 8, ["value"]),
								createVNode("select", {
									name: "status",
									value: __props.filters.status,
									"aria-label": "Status"
								}, [
									createVNode("option", { value: "all" }, "All"),
									createVNode("option", { value: "open" }, "Open"),
									createVNode("option", { value: "done" }, "Done")
								], 8, ["value"]),
								createVNode("button", { type: "submit" }, "Filter")
							]),
							createVNode("table", null, [createVNode("thead", null, [createVNode("tr", null, [
								createVNode("th", null, "Done"),
								createVNode("th", null, "Title"),
								createVNode("th", null, "Tags"),
								createVNode("th", null, "Assignee"),
								createVNode("th", null, "Due"),
								createVNode("th", null, "Priority"),
								createVNode("th", null, "Progress"),
								createVNode("th", null, "Actions")
							])]), createVNode("tbody", null, [(openBlock(true), createBlock(Fragment, null, renderList(__props.todos, (todo) => {
								return openBlock(), createBlock("tr", {
									key: todo.id,
									class: todo.done ? "done" : void 0
								}, [
									createVNode("td", null, [createVNode("input", {
										type: "checkbox",
										checked: todo.done,
										readonly: "",
										"aria-label": `Done: ${todo.title}`
									}, null, 8, ["checked", "aria-label"])]),
									createVNode("td", null, [createVNode("a", { href: `/todos/${todo.id}` }, toDisplayString(todo.title), 9, ["href"]), createVNode("p", { class: "note" }, toDisplayString(todo.note), 1)]),
									createVNode("td", null, [createVNode("ul", { class: "tags" }, [(openBlock(true), createBlock(Fragment, null, renderList(todo.tags, (tag) => {
										return openBlock(), createBlock("li", { key: tag }, [createVNode("span", null, toDisplayString(tag), 1)]);
									}), 128))])]),
									createVNode("td", null, [createVNode("span", { class: "avatar" }, toDisplayString(todo.assignee.slice(0, 2).toUpperCase()), 1), createVNode("span", null, toDisplayString(todo.assignee), 1)]),
									createVNode("td", null, [createVNode("time", { datetime: todo.dueAt }, toDisplayString(todo.dueAt.slice(0, 10)), 9, ["datetime"])]),
									createVNode("td", null, [createVNode("span", { class: `priority p${todo.priority}` }, toDisplayString(priorities[todo.priority]), 3)]),
									createVNode("td", null, [createVNode("span", { class: "progress" }, [createVNode("span", { style: { width: `${todo.progress}%` } }, null, 4)])]),
									createVNode("td", null, [createVNode("button", { type: "button" }, "Edit"), createVNode("button", { type: "button" }, "Delete")])
								], 2);
							}), 128))])]),
							createVNode("nav", { "aria-label": "Pagination" }, [
								createVNode("a", { href: `/todos?page=${__props.pagination.page - 1}` }, "Previous", 8, ["href"]),
								createVNode("span", null, "Page " + toDisplayString(__props.pagination.page) + " of " + toDisplayString(Math.ceil(__props.pagination.total / __props.pagination.perPage)), 1),
								createVNode("a", { href: `/todos?page=${__props.pagination.page + 1}` }, "Next", 8, ["href"])
							])
						];
					}),
					_: 1
				}, _parent));
			};
		}
	};
	var _sfc_setup = _sfc_main.setup;
	_sfc_main.setup = (props, ctx) => {
		const ssrContext = useSSRContext();
		(ssrContext.modules || (ssrContext.modules = /* @__PURE__ */ new Set())).add("src/pages/Todos/Index.vue");
		return _sfc_setup ? _sfc_setup(props, ctx) : void 0;
	};
	// node_modules/es-toolkit/dist/_internal/globalThis.mjs
	var globalThis_ = typeof globalThis === "object" && globalThis || typeof window === "object" && window || typeof self === "object" && self || typeof global === "object" && global || (function() {
		return this;
	})();
	// node_modules/es-toolkit/dist/function/debounce.mjs
	/**
	* Creates a debounced function that delays invoking the provided function until after `debounceMs` milliseconds
	* have elapsed since the last time the debounced function was invoked. The debounced function also has a `cancel`
	* method to cancel any pending execution.
	*
	* @template F - The type of function.
	* @param func - The function to debounce.
	* @param debounceMs - The number of milliseconds to delay.
	* @param options - The options object
	* @param options.signal - An optional AbortSignal to cancel the debounced function.
	* @param options.edges - An optional array specifying whether the function should be invoked on the leading edge, trailing edge, or both.
	* @returns A new debounced function with a `cancel` method.
	*
	* @example
	* const debouncedFunction = debounce(() => {
	*   console.log('Function executed');
	* }, 1000);
	*
	* // Will log 'Function executed' after 1 second if not called again in that time
	* debouncedFunction();
	*
	* // Will not log anything as the previous call is canceled
	* debouncedFunction.cancel();
	*
	* // With AbortSignal
	* const controller = new AbortController();
	* const signal = controller.signal;
	* const debouncedWithSignal = debounce(() => {
	*  console.log('Function executed');
	* }, 1000, { signal });
	*
	* debouncedWithSignal();
	*
	* // Will cancel the debounced function call
	* controller.abort();
	*/
	function debounce$1(func, debounceMs, { signal, edges } = {}) {
		let pendingThis = void 0;
		let pendingArgs = null;
		const leading = edges != null && edges.includes("leading");
		const trailing = edges == null || edges.includes("trailing");
		const invoke = () => {
			if (pendingArgs !== null) {
				func.apply(pendingThis, pendingArgs);
				pendingThis = void 0;
				pendingArgs = null;
			}
		};
		const onTimerEnd = () => {
			if (trailing) invoke();
			cancel();
		};
		let timeoutId = null;
		const schedule = () => {
			if (timeoutId != null) clearTimeout(timeoutId);
			timeoutId = setTimeout(() => {
				timeoutId = null;
				onTimerEnd();
			}, debounceMs);
		};
		const cancelTimer = () => {
			if (timeoutId !== null) {
				clearTimeout(timeoutId);
				timeoutId = null;
			}
		};
		const cancel = () => {
			cancelTimer();
			pendingThis = void 0;
			pendingArgs = null;
		};
		const flush = () => {
			invoke();
		};
		const debounced = function(...args) {
			if (signal === null || signal === void 0 ? void 0 : signal.aborted) return;
			pendingThis = this;
			pendingArgs = args;
			const isFirstCall = timeoutId == null;
			schedule();
			if (leading && isFirstCall) invoke();
		};
		debounced.schedule = schedule;
		debounced.cancel = cancel;
		debounced.flush = flush;
		signal === null || signal === void 0 || signal.addEventListener("abort", cancel, { once: true });
		return debounced;
	}
	// node_modules/es-toolkit/dist/function/noop.mjs
	/**
	* A no-operation function that does nothing.
	* This can be used as a placeholder or default function.
	*
	* @example
	* noop(); // Does nothing
	*
	* @returns This function does not return anything.
	*/
	function noop$2() {}
	// node_modules/es-toolkit/dist/predicate/isPrimitive.mjs
	/**
	* Checks whether a value is a JavaScript primitive.
	* JavaScript primitives include null, undefined, strings, numbers, booleans, symbols, and bigints.
	*
	* @param value The value to check.
	* @returns Returns true if `value` is a primitive, false otherwise.
	*
	* @example
	* isPrimitive(null); // true
	* isPrimitive(undefined); // true
	* isPrimitive('123'); // true
	* isPrimitive(false); // true
	* isPrimitive(true); // true
	* isPrimitive(Symbol('a')); // true
	* isPrimitive(123n); // true
	* isPrimitive({}); // false
	* isPrimitive(new Date()); // false
	* isPrimitive(new Map()); // false
	* isPrimitive(new Set()); // false
	* isPrimitive([1, 2, 3]); // false
	*/
	function isPrimitive(value) {
		return value == null || typeof value !== "object" && typeof value !== "function";
	}
	// node_modules/es-toolkit/dist/predicate/isTypedArray.mjs
	/**
	* Checks if a value is a TypedArray.
	* @param x The value to check.
	* @returns Returns true if `x` is a TypedArray, false otherwise.
	*
	* @example
	* const arr = new Uint8Array([1, 2, 3]);
	* isTypedArray(arr); // true
	*
	* const regularArray = [1, 2, 3];
	* isTypedArray(regularArray); // false
	*
	* const buffer = new ArrayBuffer(16);
	* isTypedArray(buffer); // false
	*/
	function isTypedArray$1(x) {
		return ArrayBuffer.isView(x) && !(x instanceof DataView);
	}
	// node_modules/es-toolkit/dist/predicate/isBuffer.mjs
	/**
	* Checks if the given value is a Buffer instance.
	*
	* This function tests whether the provided value is an instance of Buffer.
	* It returns `true` if the value is a Buffer, and `false` otherwise.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to `Buffer`.
	*
	* @param x - The value to check if it is a Buffer.
	* @returns Returns `true` if `x` is a Buffer, else `false`.
	*
	* @example
	* const buffer = Buffer.from("test");
	* console.log(isBuffer(buffer)); // true
	*
	* const notBuffer = "not a buffer";
	* console.log(isBuffer(notBuffer)); // false
	*/
	function isBuffer$1(x) {
		return typeof globalThis_.Buffer !== "undefined" && globalThis_.Buffer.isBuffer(x);
	}
	// node_modules/es-toolkit/dist/compat/_internal/getSymbols.mjs
	function getSymbols(object) {
		return Object.getOwnPropertySymbols(object).filter((symbol) => Object.prototype.propertyIsEnumerable.call(object, symbol));
	}
	// node_modules/es-toolkit/dist/compat/_internal/getTag.mjs
	/**
	* Gets the `toStringTag` of `value`.
	*
	* @private
	* @param {T} value The value to query.
	* @returns {string} Returns the `Object.prototype.toString.call` result.
	*/
	function getTag(value) {
		if (value == null) return value === void 0 ? "[object Undefined]" : "[object Null]";
		return Object.prototype.toString.call(value);
	}
	// node_modules/es-toolkit/dist/compat/_internal/tags.mjs
	var regexpTag = "[object RegExp]";
	var stringTag = "[object String]";
	var numberTag = "[object Number]";
	var booleanTag = "[object Boolean]";
	var argumentsTag = "[object Arguments]";
	var symbolTag = "[object Symbol]";
	var dateTag = "[object Date]";
	var mapTag = "[object Map]";
	var setTag = "[object Set]";
	var arrayTag = "[object Array]";
	var functionTag = "[object Function]";
	var arrayBufferTag = "[object ArrayBuffer]";
	var objectTag = "[object Object]";
	var errorTag = "[object Error]";
	var dataViewTag = "[object DataView]";
	var uint8ArrayTag = "[object Uint8Array]";
	var uint8ClampedArrayTag = "[object Uint8ClampedArray]";
	var uint16ArrayTag = "[object Uint16Array]";
	var uint32ArrayTag = "[object Uint32Array]";
	var bigUint64ArrayTag = "[object BigUint64Array]";
	var int8ArrayTag = "[object Int8Array]";
	var int16ArrayTag = "[object Int16Array]";
	var int32ArrayTag = "[object Int32Array]";
	var bigInt64ArrayTag = "[object BigInt64Array]";
	var float32ArrayTag = "[object Float32Array]";
	var float64ArrayTag = "[object Float64Array]";
	// node_modules/es-toolkit/dist/object/cloneDeepWith.mjs
	function cloneDeepWithImpl$1(valueToClone, keyToClone, objectToClone, stack = /* @__PURE__ */ new Map(), cloneValue) {
		const cloned = cloneValue?.(valueToClone, keyToClone, objectToClone, stack);
		if (cloned !== void 0) return cloned;
		if (isPrimitive(valueToClone)) return valueToClone;
		if (stack.has(valueToClone)) return stack.get(valueToClone);
		if (Array.isArray(valueToClone)) {
			const result = new Array(valueToClone.length);
			stack.set(valueToClone, result);
			for (let i = 0; i < valueToClone.length; i++) result[i] = cloneDeepWithImpl$1(valueToClone[i], i, objectToClone, stack, cloneValue);
			if (Object.hasOwn(valueToClone, "index")) result.index = valueToClone.index;
			if (Object.hasOwn(valueToClone, "input")) result.input = valueToClone.input;
			return result;
		}
		if (valueToClone instanceof Date) return new Date(valueToClone.getTime());
		if (valueToClone instanceof RegExp) {
			const result = new RegExp(valueToClone.source, valueToClone.flags);
			result.lastIndex = valueToClone.lastIndex;
			return result;
		}
		if (valueToClone instanceof Map) {
			const result = /* @__PURE__ */ new Map();
			stack.set(valueToClone, result);
			for (const [key, value] of valueToClone) result.set(key, cloneDeepWithImpl$1(value, key, objectToClone, stack, cloneValue));
			return result;
		}
		if (valueToClone instanceof Set) {
			const result = /* @__PURE__ */ new Set();
			stack.set(valueToClone, result);
			for (const value of valueToClone) result.add(cloneDeepWithImpl$1(value, void 0, objectToClone, stack, cloneValue));
			return result;
		}
		if (isBuffer$1(valueToClone)) return valueToClone.subarray();
		if (isTypedArray$1(valueToClone)) {
			const result = new (Object.getPrototypeOf(valueToClone)).constructor(valueToClone.length);
			stack.set(valueToClone, result);
			for (let i = 0; i < valueToClone.length; i++) result[i] = cloneDeepWithImpl$1(valueToClone[i], i, objectToClone, stack, cloneValue);
			return result;
		}
		if (valueToClone instanceof ArrayBuffer || typeof SharedArrayBuffer !== "undefined" && valueToClone instanceof SharedArrayBuffer) return valueToClone.slice(0);
		if (valueToClone instanceof DataView) {
			const result = new DataView(valueToClone.buffer.slice(0), valueToClone.byteOffset, valueToClone.byteLength);
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (typeof File !== "undefined" && valueToClone instanceof File) {
			const result = new File([valueToClone], valueToClone.name, { type: valueToClone.type });
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (typeof Blob !== "undefined" && valueToClone instanceof Blob) {
			const result = new Blob([valueToClone], { type: valueToClone.type });
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (valueToClone instanceof Error) {
			const result = structuredClone(valueToClone);
			stack.set(valueToClone, result);
			result.message = valueToClone.message;
			result.name = valueToClone.name;
			result.stack = valueToClone.stack;
			result.cause = valueToClone.cause;
			result.constructor = valueToClone.constructor;
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (valueToClone instanceof Boolean) {
			const result = new Boolean(valueToClone.valueOf());
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (valueToClone instanceof Number) {
			const result = new Number(valueToClone.valueOf());
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (valueToClone instanceof String) {
			const result = new String(valueToClone.valueOf());
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		if (typeof valueToClone === "object" && isCloneableObject$1(valueToClone)) {
			const result = Object.create(Object.getPrototypeOf(valueToClone));
			stack.set(valueToClone, result);
			copyProperties$1(result, valueToClone, objectToClone, stack, cloneValue);
			return result;
		}
		return valueToClone;
	}
	function copyProperties$1(target, source, objectToClone = target, stack, cloneValue) {
		const keys = [...Object.keys(source), ...getSymbols(source)];
		for (let i = 0; i < keys.length; i++) {
			const key = keys[i];
			const descriptor = Object.getOwnPropertyDescriptor(target, key);
			if (descriptor == null || descriptor.writable) target[key] = cloneDeepWithImpl$1(source[key], key, objectToClone, stack, cloneValue);
		}
	}
	function isCloneableObject$1(object) {
		switch (getTag(object)) {
			case argumentsTag:
			case arrayTag:
			case arrayBufferTag:
			case dataViewTag:
			case booleanTag:
			case dateTag:
			case float32ArrayTag:
			case float64ArrayTag:
			case int8ArrayTag:
			case int16ArrayTag:
			case int32ArrayTag:
			case mapTag:
			case numberTag:
			case objectTag:
			case regexpTag:
			case setTag:
			case stringTag:
			case symbolTag:
			case uint8ArrayTag:
			case uint8ClampedArrayTag:
			case uint16ArrayTag:
			case uint32ArrayTag: return true;
			default: return false;
		}
	}
	// node_modules/es-toolkit/dist/object/cloneDeep.mjs
	/**
	* Creates a deep clone of the given object.
	*
	* @template T - The type of the object.
	* @param obj - The object to clone.
	* @returns A deep clone of the given object.
	*
	* @example
	* // Clone a primitive value
	* const num = 29;
	* const clonedNum = cloneDeep(num);
	* console.log(clonedNum); // 29
	* console.log(clonedNum === num); // true
	*
	* @example
	* // Clone an array
	* const arr = [1, 2, 3];
	* const clonedArr = cloneDeep(arr);
	* console.log(clonedArr); // [1, 2, 3]
	* console.log(clonedArr === arr); // false
	*
	* @example
	* // Clone an array with nested objects
	* const arr = [1, { a: 1 }, [1, 2, 3]];
	* const clonedArr = cloneDeep(arr);
	* arr[1].a = 2;
	* console.log(arr); // [1, { a: 2 }, [1, 2, 3]]
	* console.log(clonedArr); // [1, { a: 1 }, [1, 2, 3]]
	* console.log(clonedArr === arr); // false
	*
	* @example
	* // Clone an object
	* const obj = { a: 1, b: 'es-toolkit', c: [1, 2, 3] };
	* const clonedObj = cloneDeep(obj);
	* console.log(clonedObj); // { a: 1, b: 'es-toolkit', c: [1, 2, 3] }
	* console.log(clonedObj === obj); // false
	*
	* @example
	* // Clone an object with nested objects
	* const obj = { a: 1, b: { c: 1 } };
	* const clonedObj = cloneDeep(obj);
	* obj.b.c = 2;
	* console.log(obj); // { a: 1, b: { c: 2 } }
	* console.log(clonedObj); // { a: 1, b: { c: 1 } }
	* console.log(clonedObj === obj); // false
	*/
	function cloneDeep$1(obj) {
		return cloneDeepWithImpl$1(obj, void 0, obj, /* @__PURE__ */ new Map(), void 0);
	}
	// node_modules/es-toolkit/dist/predicate/isPlainObject.mjs
	/**
	* Checks if a given value is a plain object.
	*
	* @param value - The value to check.
	* @returns True if the value is a plain object, otherwise false.
	*
	* @example
	* ```typescript
	* // ✅👇 True
	*
	* isPlainObject({ });                       // ✅
	* isPlainObject({ key: 'value' });          // ✅
	* isPlainObject({ key: new Date() });       // ✅
	* isPlainObject(new Object());              // ✅
	* isPlainObject(Object.create(null));       // ✅
	* isPlainObject({ nested: { key: true} });  // ✅
	* isPlainObject(new Proxy({}, {}));         // ✅
	* isPlainObject({ [Symbol('tag')]: 'A' });  // ✅
	*
	* // ✅👇 (cross-realms, node context, workers, ...)
	* const runInNewContext = await import('node:vm').then(
	*     (mod) => mod.runInNewContext
	* );
	* isPlainObject(runInNewContext('({})'));   // ✅
	*
	* // ❌👇 False
	*
	* class Test { };
	* isPlainObject(new Test())           // ❌
	* isPlainObject(10);                  // ❌
	* isPlainObject(null);                // ❌
	* isPlainObject('hello');             // ❌
	* isPlainObject([]);                  // ❌
	* isPlainObject(new Date());          // ❌
	* isPlainObject(new Uint8Array([1])); // ❌
	* isPlainObject(Buffer.from('ABC'));  // ❌
	* isPlainObject(Promise.resolve({})); // ❌
	* isPlainObject(Object.create({}));   // ❌
	* isPlainObject(new (class Cls {}));  // ❌
	* isPlainObject(globalThis);          // ❌,
	* ```
	*/
	function isPlainObject$2(value) {
		if (!value || typeof value !== "object") return false;
		const proto = Object.getPrototypeOf(value);
		if (!(proto === null || proto === Object.prototype || Object.getPrototypeOf(proto) === null)) return false;
		return Object.prototype.toString.call(value) === "[object Object]";
	}
	// node_modules/es-toolkit/dist/_internal/isUnsafeProperty.mjs
	/**
	* Checks if a property key is unsafe to access or copy directly.
	*
	* This function is used in functions like `get` and `merge` to prevent
	* prototype pollution attacks by identifying `__proto__`, which modifies the object's
	* prototype chain. `constructor` and `prototype` stay accessible here because lodash
	* keeps reads of them unrestricted; write paths use `isUnsafeToWriteProperty` instead,
	* which also blocks those keys.
	*
	* @param key - The property key to check
	* @returns `true` if the property is unsafe to access directly, `false` otherwise
	* @internal
	*/
	function isUnsafeProperty(key) {
		return key === "__proto__";
	}
	// node_modules/es-toolkit/dist/compat/predicate/isPlainObject.mjs
	/**
	* Checks if a given value is a plain object.
	*
	* A plain object is an object created by the `{}` literal, `new Object()`, or
	* `Object.create(null)`.
	*
	* This function also handles objects with custom
	* `Symbol.toStringTag` properties.
	*
	* `Symbol.toStringTag` is a built-in symbol that a constructor can use to customize the
	* default string description of objects.
	*
	* @param [object] - The value to check.
	* @returns True if the value is a plain object, otherwise false.
	*
	* @example
	* console.log(isPlainObject({})); // true
	* console.log(isPlainObject([])); // false
	* console.log(isPlainObject(null)); // false
	* console.log(isPlainObject(Object.create(null))); // true
	* console.log(isPlainObject(new Map())); // false
	*/
	function isPlainObject$1(object) {
		if (typeof object !== "object") return false;
		if (object == null) return false;
		if (Object.getPrototypeOf(object) === null) return true;
		if (Object.prototype.toString.call(object) !== "[object Object]") {
			var _Object$getOwnPropert;
			const tag = object[Symbol.toStringTag];
			if (tag == null) return false;
			if (!((_Object$getOwnPropert = Object.getOwnPropertyDescriptor(object, Symbol.toStringTag)) === null || _Object$getOwnPropert === void 0 ? void 0 : _Object$getOwnPropert.writable)) return false;
			return object.toString() === `[object ${tag}]`;
		}
		let proto = object;
		while (Object.getPrototypeOf(proto) !== null) proto = Object.getPrototypeOf(proto);
		return Object.getPrototypeOf(object) === proto;
	}
	// node_modules/es-toolkit/dist/compat/util/eq.mjs
	/**
	* Performs a `SameValueZero` comparison between two values to determine if they are equivalent.
	*
	* @param value The value to compare.
	* @param other The other value to compare.
	* @returns Returns `true` if the values are equivalent, else `false`.
	*
	* @example
	* eq(1, 1); // true
	* eq(0, -0); // true
	* eq(NaN, NaN); // true
	* eq('a', Object('a')); // false
	*/
	function eq(value, other) {
		return value === other || Number.isNaN(value) && Number.isNaN(other);
	}
	// node_modules/es-toolkit/dist/predicate/isEqualWith.mjs
	/**
	* Compares two values for equality using a custom comparison function.
	*
	* The custom function allows for fine-tuned control over the comparison process. If it returns a boolean, that result determines the equality. If it returns undefined, the function falls back to the default equality comparison.
	*
	* This function also uses the custom equality function to compare values inside objects,
	* arrays, maps, sets, and other complex structures, ensuring a deep comparison.
	*
	* This approach provides flexibility in handling complex comparisons while maintaining efficient default behavior for simpler cases.
	*
	* The custom comparison function can take up to six parameters:
	* - `x`: The value from the first object `a`.
	* - `y`: The value from the second object `b`.
	* - `property`: The property key used to get `x` and `y`.
	* - `xParent`: The parent of the first value `x`.
	* - `yParent`: The parent of the second value `y`.
	* - `stack`: An internal stack (Map) to handle circular references.
	*
	* @param a - The first value to compare.
	* @param b - The second value to compare.
	* @param areValuesEqual - A function to customize the comparison.
	*   If it returns a boolean, that result will be used. If it returns undefined,
	*   the default equality comparison will be used.
	* @returns `true` if the values are equal according to the customizer, otherwise `false`.
	*
	* @example
	* const customizer = (a, b) => {
	*   if (typeof a === 'string' && typeof b === 'string') {
	*     return a.toLowerCase() === b.toLowerCase();
	*   }
	* };
	* isEqualWith('Hello', 'hello', customizer); // true
	* isEqualWith({ a: 'Hello' }, { a: 'hello' }, customizer); // true
	* isEqualWith([1, 2, 3], [1, 2, 3], customizer); // true
	*/
	function isEqualWith(a, b, areValuesEqual) {
		return isEqualWithImpl(a, b, void 0, void 0, void 0, void 0, areValuesEqual);
	}
	function isEqualWithImpl(a, b, property, aParent, bParent, stack, areValuesEqual) {
		const result = areValuesEqual(a, b, property, aParent, bParent, stack);
		if (result !== void 0) return result;
		if (typeof a === typeof b) switch (typeof a) {
			case "bigint":
			case "string":
			case "boolean":
			case "symbol":
			case "undefined": return a === b;
			case "number": return a === b || Object.is(a, b);
			case "function": return a === b;
			case "object": return areObjectsEqual(a, b, stack, areValuesEqual);
		}
		return areObjectsEqual(a, b, stack, areValuesEqual);
	}
	function areObjectsEqual(a, b, stack, areValuesEqual) {
		if (Object.is(a, b)) return true;
		let aTag = getTag(a);
		let bTag = getTag(b);
		if (aTag === "[object Arguments]") aTag = objectTag;
		if (bTag === "[object Arguments]") bTag = objectTag;
		if (aTag !== bTag) return false;
		switch (aTag) {
			case stringTag: return a.toString() === b.toString();
			case numberTag: return eq(a.valueOf(), b.valueOf());
			case booleanTag:
			case dateTag:
			case symbolTag: return Object.is(a.valueOf(), b.valueOf());
			case regexpTag: return a.source === b.source && a.flags === b.flags;
			case functionTag: return a === b;
		}
		stack = stack ?? /* @__PURE__ */ new Map();
		const aStack = stack.get(a);
		const bStack = stack.get(b);
		if (aStack != null && bStack != null) return aStack === b;
		stack.set(a, b);
		stack.set(b, a);
		try {
			switch (aTag) {
				case mapTag:
					if (a.size !== b.size) return false;
					for (const [key, value] of a.entries()) if (!b.has(key) || !isEqualWithImpl(value, b.get(key), key, a, b, stack, areValuesEqual)) return false;
					return true;
				case setTag: {
					if (a.size !== b.size) return false;
					const aValues = Array.from(a.values());
					const bValues = Array.from(b.values());
					for (let i = 0; i < aValues.length; i++) {
						const aValue = aValues[i];
						const index = bValues.findIndex((bValue) => {
							return isEqualWithImpl(aValue, bValue, void 0, a, b, stack, areValuesEqual);
						});
						if (index === -1) return false;
						bValues.splice(index, 1);
					}
					return true;
				}
				case arrayTag:
				case uint8ArrayTag:
				case uint8ClampedArrayTag:
				case uint16ArrayTag:
				case uint32ArrayTag:
				case bigUint64ArrayTag:
				case int8ArrayTag:
				case int16ArrayTag:
				case int32ArrayTag:
				case bigInt64ArrayTag:
				case float32ArrayTag:
				case float64ArrayTag:
					if (isBuffer$1(a) !== isBuffer$1(b)) return false;
					if (a.length !== b.length) return false;
					for (let i = 0; i < a.length; i++) if (!isEqualWithImpl(a[i], b[i], i, a, b, stack, areValuesEqual)) return false;
					return true;
				case arrayBufferTag:
					if (a.byteLength !== b.byteLength) return false;
					return areObjectsEqual(new Uint8Array(a), new Uint8Array(b), stack, areValuesEqual);
				case dataViewTag:
					if (a.byteLength !== b.byteLength || a.byteOffset !== b.byteOffset) return false;
					return areObjectsEqual(new Uint8Array(a), new Uint8Array(b), stack, areValuesEqual);
				case errorTag: return a.name === b.name && a.message === b.message;
				case objectTag: {
					if (!(areObjectsEqual(a.constructor, b.constructor, stack, areValuesEqual) || isPlainObject$2(a) && isPlainObject$2(b))) return false;
					const aKeys = [...Object.keys(a), ...getSymbols(a)];
					const bKeys = [...Object.keys(b), ...getSymbols(b)];
					if (aKeys.length !== bKeys.length) return false;
					for (let i = 0; i < aKeys.length; i++) {
						const propKey = aKeys[i];
						const aProp = a[propKey];
						if (!Object.hasOwn(b, propKey)) return false;
						const bProp = b[propKey];
						if (!isEqualWithImpl(aProp, bProp, propKey, a, b, stack, areValuesEqual)) return false;
					}
					return true;
				}
				default: return false;
			}
		} finally {
			stack.delete(a);
			stack.delete(b);
		}
	}
	// node_modules/es-toolkit/dist/predicate/isEqual.mjs
	/**
	* Checks if two values are equal, including support for `Date`, `RegExp`, and deep object comparison.
	*
	* @param a - The first value to compare.
	* @param b - The second value to compare.
	* @returns `true` if the values are equal, otherwise `false`.
	*
	* @example
	* isEqual(1, 1); // true
	* isEqual({ a: 1 }, { a: 1 }); // true
	* isEqual(/abc/g, /abc/g); // true
	* isEqual(new Date('2020-01-01'), new Date('2020-01-01')); // true
	* isEqual([1, 2, 3], [1, 2, 3]); // true
	*/
	function isEqual(a, b) {
		return isEqualWith(a, b, noop$2);
	}
	// node_modules/es-toolkit/dist/predicate/isLength.mjs
	/**
	* Checks if a given value is a valid length.
	*
	* A valid length is of type `number`, is a non-negative integer, and is less than or equal to
	* JavaScript's maximum safe integer (`Number.MAX_SAFE_INTEGER`).
	* It returns `true` if the value is a valid length, and `false` otherwise.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the
	* argument to a valid length (`number`).
	*
	* @param value The value to check.
	* @returns Returns `true` if `value` is a valid length, else `false`.
	*
	* @example
	* isLength(0); // true
	* isLength(42); // true
	* isLength(-1); // false
	* isLength(1.5); // false
	* isLength(Number.MAX_SAFE_INTEGER); // true
	* isLength(Number.MAX_SAFE_INTEGER + 1); // false
	*/
	function isLength(value) {
		return Number.isSafeInteger(value) && value >= 0;
	}
	// node_modules/es-toolkit/dist/compat/predicate/isArrayLike.mjs
	/**
	* Checks if `value` is array-like.
	*
	* @param value The value to check.
	* @returns Returns `true` if `value` is array-like, else `false`.
	*
	* @example
	* isArrayLike([1, 2, 3]); // true
	* isArrayLike('abc'); // true
	* isArrayLike({ 0: 'a', length: 1 }); // true
	* isArrayLike({}); // false
	* isArrayLike(null); // false
	* isArrayLike(undefined); // false
	*/
	function isArrayLike(value) {
		return value != null && typeof value !== "function" && isLength(value.length);
	}
	// node_modules/es-toolkit/dist/compat/predicate/isSymbol.mjs
	/**
	* Check whether a value is a symbol.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to `symbol`.
	*
	* @param value The value to check.
	* @returns Returns `true` if `value` is a symbol, else `false`.
	* @example
	* isSymbol(Symbol.iterator);
	* // => true
	*
	* isSymbol('abc');
	* // => false
	*/
	function isSymbol(value) {
		return typeof value === "symbol" || value instanceof Symbol;
	}
	// node_modules/es-toolkit/dist/compat/_internal/baseToString.mjs
	/**
	* Converts `value` to a string like Lodash's `baseToString`.
	*
	* Unlike `toString`, `null` and `undefined` are not special-cased, so `null` becomes `'null'`.
	*
	* @param value - The value to convert.
	* @returns The converted string.
	*/
	function baseToString(value) {
		if (typeof value === "string") return value;
		if (Array.isArray(value)) {
			let result = "";
			for (let i = 0; i < value.length; i++) {
				if (i > 0) result += ",";
				result += baseToString(value[i]);
			}
			return result;
		}
		if (isSymbol(value)) return value.toString();
		const result = value + "";
		if (result === "0" && Object.is(Number(value), -0)) return "-0";
		return result;
	}
	// node_modules/es-toolkit/dist/compat/util/toString.mjs
	/**
	* Converts `value` to a string.
	*
	* An empty string is returned for `null` and `undefined` values.
	* The sign of `-0` is preserved.
	*
	* @param value - The value to convert.
	* @returns Returns the converted string.
	*
	* @example
	* toString(null) // returns ''
	* toString(undefined) // returns ''
	* toString(-0) // returns '-0'
	* toString([1, 2, -0]) // returns '1,2,-0'
	* toString([Symbol('a'), Symbol('b')]) // returns 'Symbol(a),Symbol(b)'
	*/
	function toString(value) {
		if (value == null) return "";
		return baseToString(value);
	}
	// node_modules/es-toolkit/dist/compat/_internal/toKey.mjs
	/**
	* Converts `value` to a string key if it's not a string or symbol.
	*
	* @private
	* @param {unknown} value The value to inspect.
	* @returns {string|symbol} Returns the key.
	*/
	function toKey(value) {
		var _value$valueOf;
		if (typeof value === "string" || typeof value === "symbol") return value;
		if (Object.is(value === null || value === void 0 || (_value$valueOf = value.valueOf) === null || _value$valueOf === void 0 ? void 0 : _value$valueOf.call(value), -0)) return "-0";
		return String(value);
	}
	// node_modules/es-toolkit/dist/compat/util/toPath.mjs
	/**
	* Converts a deep key string into an array of path segments.
	*
	* This function takes a string representing a deep key (e.g., 'a.b.c' or 'a[b][c]') and breaks it down into an array of strings, each representing a segment of the path.
	*
	* @param deepKey - The deep key string to convert.
	* @returns An array of strings, each representing a segment of the path.
	*
	* Examples:
	*
	* toPath('a.b.c') // Returns ['a', 'b', 'c']
	* toPath('a[b][c]') // Returns ['a', 'b', 'c']
	* toPath('.a.b.c') // Returns ['', 'a', 'b', 'c']
	* toPath('a["b.c"].d') // Returns ['a', 'b.c', 'd']
	* toPath('') // Returns []
	* toPath('.a[b].c.d[e]["f.g"].h') // Returns ['', 'a', 'b', 'c', 'd', 'e', 'f.g', 'h']
	*/
	function toPath(deepKey) {
		if (Array.isArray(deepKey)) return deepKey.map(toKey);
		if (typeof deepKey === "symbol") return [deepKey];
		deepKey = toString(deepKey);
		const result = [];
		const length = deepKey.length;
		if (length === 0) return result;
		let index = 0;
		let key = "";
		let quoteChar = "";
		let bracket = false;
		let bracketHadQuote = false;
		const bracketNumberRegex = /^-?\d+(?:\.\d+)?$/;
		if (deepKey.charCodeAt(0) === 46) result.push("");
		while (index < length) {
			const char = deepKey[index];
			if (quoteChar) {
				if (char === "\\" && index + 1 < length) {
					index++;
					key += deepKey[index];
				} else if (char === quoteChar) quoteChar = "";
				else key += char;
			} else if (bracket) {
				if (char === "\"" || char === "'") {
					quoteChar = char;
					bracketHadQuote = true;
				} else if (char === "]") {
					bracket = false;
					if (!bracketHadQuote && key.includes(".") && !bracketNumberRegex.test(key)) {
						const segments = key.split(".");
						for (let i = 0; i < segments.length; i++) if (segments[i] !== "") result.push(segments[i]);
					} else result.push(key);
					key = "";
				} else key += char;
			} else if (char === "[") {
				bracket = true;
				bracketHadQuote = false;
				if (key) {
					result.push(key);
					key = "";
				}
			} else if (char === ".") {
				if (key) {
					result.push(key);
					key = "";
				}
				const next = deepKey[index + 1];
				if (next === void 0 || next === ".") result.push("");
			} else key += char;
			index++;
		}
		if (key) result.push(key);
		return result;
	}
	// node_modules/es-toolkit/dist/compat/_internal/hasOwn.mjs
	var hasOwnProperty = Object.prototype.hasOwnProperty;
	/**
	* Checks if `key` is an own property of `object`, like `Object.hasOwn`, which is not available on ES2015 engines.
	*
	* @param object - The object to inspect.
	* @param key - The key to check.
	* @returns `true` if `key` is an own property of `object`, otherwise `false`.
	*/
	function hasOwn(object, key) {
		return hasOwnProperty.call(object, key);
	}
	// node_modules/es-toolkit/dist/compat/_internal/isDeepKey.mjs
	/** Matches any deep property path. Examples: `a.b`, `a[0]`, `a["b"]` */
	var regexIsDeepProp$1 = /\.|(\[(?:[^[\]]*|(["'])(?:(?!\2)[^\\]|\\.)*?\2)\])/;
	/**
	* Checks if a given key is a deep key.
	*
	* A deep key is a string that contains a dot (.) or square brackets with a property accessor.
	*
	* @param {PropertyKey} key - The key to check.
	* @returns {boolean} - Returns true if the key is a deep key, otherwise false.
	*
	* Examples:
	*
	* isDeepKey('a.b') // true
	* isDeepKey('a[b]') // true
	* isDeepKey('a') // false
	* isDeepKey(123) // false
	* isDeepKey('a.b.c') // true
	* isDeepKey('a[b][c]') // true
	* isDeepKey('a.') // false
	* isDeepKey('.a') // false
	* isDeepKey('a[b') // false
	* isDeepKey('a]b]') // false
	* isDeepKey('a][b') // false
	* isDeepKey('') // false
	* isDeepKey('a[0]') // true
	*
	*/
	function isDeepKey(key) {
		switch (typeof key) {
			case "number":
			case "symbol": return false;
			case "string":
				if (key === "" || key.startsWith(".") || key.endsWith(".")) return false;
				return regexIsDeepProp$1.test(key);
			default: return false;
		}
	}
	// node_modules/es-toolkit/dist/compat/object/get.mjs
	/**
	* Retrieves the value at a given path from an object. If the resolved value is undefined, the defaultValue is returned instead.
	*
	* @param object - The object to query.
	* @param path - The path of the property to get.
	* @param [defaultValue] - The value returned if the resolved value is undefined.
	* @returns Returns the resolved value.
	*
	* @example
	* const object = { a: { b: { c: 1 } } };
	* get(object, 'a.b.c');
	* // => 1
	*
	* get(object, ['a', 'b', 'c']);
	* // => 1
	*
	* get(object, 'a.b.d', 'default');
	* // => 'default'
	*/
	function get(object, path, defaultValue) {
		if (object == null) return defaultValue;
		switch (typeof path) {
			case "string": {
				if (isUnsafeProperty(path)) return defaultValue;
				const result = object[path];
				if (result === void 0) {
					if (isDeepKey(path) && !hasOwn(object, path)) return get(object, toPath(path), defaultValue);
					else return defaultValue;
				}
				return result;
			}
			case "number":
			case "symbol": {
				if (typeof path === "number") path = toKey(path);
				const result = object[path];
				if (result === void 0) return defaultValue;
				return result;
			}
			default: {
				if (Array.isArray(path)) return getWithPath(object, path, defaultValue);
				if (Object.is(path === null || path === void 0 ? void 0 : path.valueOf(), -0)) path = "-0";
				else path = String(path);
				if (isUnsafeProperty(path)) return defaultValue;
				const result = object[path];
				if (result === void 0) return defaultValue;
				return result;
			}
		}
	}
	function getWithPath(object, path, defaultValue) {
		if (path.length === 0) return defaultValue;
		let current = object;
		for (let index = 0; index < path.length; index++) {
			if (current == null) return defaultValue;
			if (isUnsafeProperty(path[index])) return defaultValue;
			current = current[path[index]];
		}
		if (current === void 0) return defaultValue;
		return current;
	}
	// node_modules/es-toolkit/dist/compat/predicate/isObject.mjs
	/**
	* Checks if the given value is an object. An object is a value that is
	* not a primitive type (string, number, boolean, symbol, null, or undefined).
	*
	* This function tests whether the provided value is an object or not.
	* It returns `true` if the value is an object, and `false` otherwise.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to an object value.
	*
	* @param value - The value to check if it is an object.
	* @returns `true` if the value is an object, `false` otherwise.
	*
	* @example
	* const value1 = {};
	* const value2 = [1, 2, 3];
	* const value3 = () => {};
	* const value4 = null;
	*
	* console.log(isObject(value1)); // true
	* console.log(isObject(value2)); // true
	* console.log(isObject(value3)); // true
	* console.log(isObject(value4)); // false
	*/
	function isObject(value) {
		return value !== null && (typeof value === "object" || typeof value === "function");
	}
	// node_modules/es-toolkit/dist/compat/predicate/isBuffer.mjs
	/**
	* Checks if the given value is a Buffer instance.
	*
	* This function tests whether the provided value is an instance of Buffer.
	* It returns `true` if the value is a Buffer, and `false` otherwise.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to `Buffer`.
	*
	* @param x - The value to check if it is a Buffer.
	* @returns Returns `true` if `x` is a Buffer, else `false`.
	*
	* @example
	* const buffer = Buffer.from("test");
	* console.log(isBuffer(buffer)); // true
	*
	* const notBuffer = "not a buffer";
	* console.log(isBuffer(notBuffer)); // false
	*/
	function isBuffer(x) {
		return isBuffer$1(x);
	}
	// node_modules/es-toolkit/dist/compat/predicate/isTypedArray.mjs
	/**
	* Checks if a value is a TypedArray.
	* @param x The value to check.
	* @returns Returns true if `x` is a TypedArray, false otherwise.
	*
	* @example
	* const arr = new Uint8Array([1, 2, 3]);
	* isTypedArray(arr); // true
	*
	* const regularArray = [1, 2, 3];
	* isTypedArray(regularArray); // false
	*
	* const buffer = new ArrayBuffer(16);
	* isTypedArray(buffer); // false
	*/
	function isTypedArray(x) {
		return isTypedArray$1(x);
	}
	// node_modules/es-toolkit/dist/compat/object/cloneDeepWith.mjs
	/**
	* Creates a deep clone of the given object using a customizer function.
	*
	* @template T - The type of the object.
	* @param obj - The object to clone.
	* @param [cloneValue] - A function to customize the cloning process.
	* @returns A deep clone of the given object.
	*
	* @example
	* // Clone a primitive value
	* const num = 29;
	* const clonedNum = cloneDeepWith(num);
	* console.log(clonedNum); // 29
	* console.log(clonedNum === num); // true
	*
	* @example
	* // Clone an object with a customizer
	* const obj = { a: 1, b: 2 };
	* const clonedObj = cloneDeepWith(obj, (value) => {
	*   if (typeof value === 'number') {
	*     return value * 2; // Double the number
	*   }
	* });
	* console.log(clonedObj); // { a: 2, b: 4 }
	* console.log(clonedObj === obj); // false
	*
	* @example
	* // Clone an array with a customizer
	* const arr = [1, 2, 3];
	* const clonedArr = cloneDeepWith(arr, (value) => {
	*   if (typeof value === 'number') {
	*     return value + 1; // Increment each number
	*   }
	* });
	* console.log(clonedArr); // [2, 3, 4]
	* console.log(clonedArr === arr); // false
	*/
	function cloneDeepWith(obj, customizer) {
		return cloneDeepWithImpl(obj, void 0, obj, /* @__PURE__ */ new Map(), customizer);
	}
	function cloneDeepWithImpl(valueToClone, keyToClone, objectToClone, stack, customizer) {
		if (customizer != null) {
			const cloned = customizer(valueToClone, keyToClone, objectToClone, stack);
			if (cloned !== void 0) return cloned;
		}
		if (isPrimitive(valueToClone)) return valueToClone;
		if (stack.has(valueToClone)) return stack.get(valueToClone);
		if (Array.isArray(valueToClone)) {
			const result = new Array(valueToClone.length);
			stack.set(valueToClone, result);
			for (let i = 0; i < valueToClone.length; i++) result[i] = cloneDeepWithImpl(valueToClone[i], i, objectToClone, stack, customizer);
			if (hasOwn(valueToClone, "index")) result.index = valueToClone.index;
			if (hasOwn(valueToClone, "input")) result.input = valueToClone.input;
			return result;
		}
		if (valueToClone instanceof Date) return new Date(valueToClone.getTime());
		if (valueToClone instanceof RegExp) {
			const result = new RegExp(valueToClone.source, valueToClone.flags);
			result.lastIndex = valueToClone.lastIndex;
			return result;
		}
		if (valueToClone instanceof Map) {
			const result = /* @__PURE__ */ new Map();
			stack.set(valueToClone, result);
			valueToClone.forEach((value, key) => {
				result.set(key, cloneDeepWithImpl(value, key, objectToClone, stack, customizer));
			});
			return result;
		}
		if (valueToClone instanceof Set) {
			const result = /* @__PURE__ */ new Set();
			stack.set(valueToClone, result);
			valueToClone.forEach((value) => {
				result.add(cloneDeepWithImpl(value, void 0, objectToClone, stack, customizer));
			});
			return result;
		}
		if (isBuffer(valueToClone)) return valueToClone.subarray();
		if (isTypedArray(valueToClone)) {
			const result = new (Object.getPrototypeOf(valueToClone)).constructor(valueToClone.length);
			stack.set(valueToClone, result);
			for (let i = 0; i < valueToClone.length; i++) result[i] = cloneDeepWithImpl(valueToClone[i], i, objectToClone, stack, customizer);
			return result;
		}
		if (valueToClone instanceof ArrayBuffer || typeof SharedArrayBuffer !== "undefined" && valueToClone instanceof SharedArrayBuffer) return valueToClone.slice(0);
		if (valueToClone instanceof DataView) {
			const result = new DataView(valueToClone.buffer.slice(0), valueToClone.byteOffset, valueToClone.byteLength);
			stack.set(valueToClone, result);
			copyProperties(result, valueToClone, objectToClone, stack, customizer);
			return result;
		}
		if (typeof File !== "undefined" && valueToClone instanceof File) {
			const result = new File([valueToClone], valueToClone.name, { type: valueToClone.type });
			stack.set(valueToClone, result);
			copyProperties(result, valueToClone, objectToClone, stack, customizer);
			return result;
		}
		if (typeof Blob !== "undefined" && valueToClone instanceof Blob) {
			const result = new Blob([valueToClone], { type: valueToClone.type });
			stack.set(valueToClone, result);
			copyProperties(result, valueToClone, objectToClone, stack, customizer);
			return result;
		}
		const tag = getTag(valueToClone);
		if (tag === "[object Error]") {
			if (valueToClone === objectToClone) return {};
			return valueToClone;
		}
		switch (tag) {
			case numberTag:
			case stringTag:
			case booleanTag: {
				const result = new valueToClone.constructor(valueToClone.valueOf());
				stack.set(valueToClone, result);
				copyProperties(result, valueToClone, objectToClone, stack, customizer);
				return result;
			}
			case argumentsTag: {
				const result = {};
				stack.set(valueToClone, result);
				copyProperties(result, valueToClone, objectToClone, stack, customizer);
				result.length = valueToClone.length;
				result[Symbol.iterator] = valueToClone[Symbol.iterator];
				return result;
			}
		}
		if (typeof valueToClone === "object" && isCloneableObject(tag)) {
			const result = tag === "[object Object]" && typeof valueToClone.constructor !== "function" ? {} : Object.create(Object.getPrototypeOf(valueToClone));
			stack.set(valueToClone, result);
			copyProperties(result, valueToClone, objectToClone, stack, customizer);
			return result;
		}
		return valueToClone;
	}
	function copyProperties(target, source, objectToClone, stack, customizer) {
		const keys = [...Object.keys(source), ...getSymbols(source)];
		for (let i = 0; i < keys.length; i++) {
			const key = keys[i];
			const descriptor = Object.getOwnPropertyDescriptor(target, key);
			if (descriptor == null || descriptor.writable) target[key] = cloneDeepWithImpl(source[key], key, objectToClone, stack, customizer);
		}
	}
	function isCloneableObject(tag) {
		switch (tag) {
			case argumentsTag:
			case arrayTag:
			case arrayBufferTag:
			case dataViewTag:
			case booleanTag:
			case dateTag:
			case float32ArrayTag:
			case float64ArrayTag:
			case int8ArrayTag:
			case int16ArrayTag:
			case int32ArrayTag:
			case mapTag:
			case numberTag:
			case objectTag:
			case regexpTag:
			case setTag:
			case stringTag:
			case symbolTag:
			case uint8ArrayTag:
			case uint8ClampedArrayTag:
			case uint16ArrayTag:
			case uint32ArrayTag: return true;
			default: return false;
		}
	}
	// node_modules/es-toolkit/dist/compat/object/cloneDeep.mjs
	/**
	* Creates a deep clone of the given object.
	*
	* @template T - The type of the object.
	* @param obj - The object to clone.
	* @returns A deep clone of the given object.
	*
	* @example
	* // Clone a primitive value
	* const num = 29;
	* const clonedNum = clone(num);
	* console.log(clonedNum); // 29
	* console.log(clonedNum === num); // true
	*
	* @example
	* // Clone an array
	* const arr = [1, 2, 3];
	* const clonedArr = cloneDeep(arr);
	* console.log(clonedArr); // [1, 2, 3]
	* console.log(clonedArr === arr); // false
	*
	* @example
	* // Clone an array with nested objects
	* const arr = [1, { a: 1 }, [1, 2, 3]];
	* const clonedArr = cloneDeep(arr);
	* arr[1].a = 2;
	* console.log(arr); // [1, { a: 2 }, [1, 2, 3]]
	* console.log(clonedArr); // [1, { a: 1 }, [1, 2, 3]]
	* console.log(clonedArr === arr); // false
	*
	* @example
	* // Clone an object
	* const obj = { a: 1, b: 'es-toolkit', c: [1, 2, 3] };
	* const clonedObj = cloneDeep(obj);
	* console.log(clonedObj); // { a: 1, b: 'es-toolkit', c: [1, 2, 3] }
	* console.log(clonedObj === obj); // false
	*
	* @example
	* // Clone an object with nested objects
	* const obj = { a: 1, b: { c: 1 } };
	* const clonedObj = cloneDeep(obj);
	* obj.b.c = 2;
	* console.log(obj); // { a: 1, b: { c: 2 } }
	* console.log(clonedObj); // { a: 1, b: { c: 1 } }
	* console.log(clonedObj === obj); // false
	*/
	function cloneDeep(obj) {
		return cloneDeepWith(obj);
	}
	// node_modules/es-toolkit/dist/compat/predicate/isArguments.mjs
	/**
	* Checks if the given value is an arguments object.
	*
	* This function tests whether the provided value is an arguments object or not.
	* It returns `true` if the value is an arguments object, and `false` otherwise.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to an arguments object.
	*
	* @param value - The value to test if it is an arguments object.
	* @returns `true` if the value is an arguments, `false` otherwise.
	*
	* @example
	* const args = (function() { return arguments; })();
	* const strictArgs = (function() { 'use strict'; return arguments; })();
	* const value = [1, 2, 3];
	*
	* console.log(isArguments(args)); // true
	* console.log(isArguments(strictArgs)); // true
	* console.log(isArguments(value)); // false
	*/
	function isArguments(value) {
		return value !== null && typeof value === "object" && getTag(value) === "[object Arguments]";
	}
	// node_modules/es-toolkit/dist/compat/_internal/isIndex.mjs
	var IS_UNSIGNED_INTEGER = /^(?:0|[1-9]\d*)$/;
	function isIndex(value, length = Number.MAX_SAFE_INTEGER) {
		switch (typeof value) {
			case "number": return Number.isInteger(value) && value >= 0 && value < length;
			case "symbol": return false;
			case "string": return IS_UNSIGNED_INTEGER.test(value);
		}
	}
	// node_modules/es-toolkit/dist/compat/object/has.mjs
	/**
	* Checks if a given path exists within an object.
	*
	* You can provide the path as a single property key, an array of property keys,
	* or a string representing a deep path.
	*
	* If the path is an index and the object is an array or an arguments object, the function will verify
	* if the index is valid and within the bounds of the array or arguments object, even if the array or
	* arguments object is sparse (i.e., not all indexes are defined).
	*
	* @param object - The object to query.
	* @param path - The path to check. This can be a single property key,
	*        an array of property keys, or a string representing a deep path.
	* @returns Returns `true` if the path exists in the object, `false` otherwise.
	*
	* @example
	*
	* const obj = { a: { b: { c: 3 } } };
	*
	* has(obj, 'a'); // true
	* has(obj, ['a', 'b']); // true
	* has(obj, ['a', 'b', 'c']); // true
	* has(obj, 'a.b.c'); // true
	* has(obj, 'a.b.d'); // false
	* has(obj, ['a', 'b', 'c', 'd']); // false
	* has([], 0); // false
	* has([1, 2, 3], 2); // true
	* has([1, 2, 3], 5); // false
	*/
	function has(object, path) {
		let resolvedPath;
		if (Array.isArray(path)) resolvedPath = path;
		else if (typeof path === "string" && isDeepKey(path) && !(path in Object(object))) resolvedPath = toPath(path);
		else resolvedPath = [path];
		if (resolvedPath.length === 0) return false;
		let current = object;
		for (let i = 0; i < resolvedPath.length; i++) {
			const key = toKey(resolvedPath[i]);
			if (current == null || !hasOwn(current, key)) {
				if (!((Array.isArray(current) || isArguments(current)) && isIndex(key) && Number(key) < current.length)) return false;
			}
			current = current[key];
		}
		return true;
	}
	// node_modules/es-toolkit/dist/compat/predicate/isObjectLike.mjs
	/**
	* Checks if the given value is object-like.
	*
	* A value is object-like if its type is object and it is not null.
	*
	* This function can also serve as a type predicate in TypeScript, narrowing the type of the argument to an object-like value.
	*
	* @param value - The value to test if it is an object-like.
	* @returns `true` if the value is an object-like, `false` otherwise.
	*
	* @example
	* const value1 = { a: 1 };
	* const value2 = [1, 2, 3];
	* const value3 = 'abc';
	* const value4 = () => {};
	* const value5 = null;
	*
	* console.log(isObjectLike(value1)); // true
	* console.log(isObjectLike(value2)); // true
	* console.log(isObjectLike(value3)); // false
	* console.log(isObjectLike(value4)); // false
	* console.log(isObjectLike(value5)); // false
	*/
	function isObjectLike(value) {
		return typeof value === "object" && value !== null;
	}
	// node_modules/es-toolkit/dist/compat/predicate/isArrayLikeObject.mjs
	/**
	* Checks if the given value is a non-primitive, array-like object.
	*
	* @param value The value to check.
	* @returns `true` if the value is a non-primitive, array-like object, `false` otherwise.
	*
	* @example
	* isArrayLikeObject([1, 2, 3]); // true
	* isArrayLikeObject({ 0: 'a', length: 1 }); // true
	* isArrayLikeObject('abc'); // false
	* isArrayLikeObject(()=>{}); // false
	*/
	function isArrayLikeObject(value) {
		return isObjectLike(value) && isArrayLike(value);
	}
	// node_modules/es-toolkit/dist/compat/_internal/isKey.mjs
	/**  Matches any deep property path. (e.g. `a.b[0].c`)*/
	var regexIsDeepProp = /\.|\[(?:[^[\]]*|(["'])(?:(?!\1)[^\\]|\\.)*?\1)\]/;
	/**  Matches any word character (alphanumeric & underscore).*/
	var regexIsPlainProp = /^\w*$/;
	/**
	* Checks if `value` is a property name and not a property path. (It's ok that the `value` is not in the keys of the `object`)
	* @param {unknown} value The value to check.
	* @param {unknown} object The object to query.
	* @returns {boolean} Returns `true` if `value` is a property name, else `false`.
	*
	* @example
	* isKey('a', { a: 1 });
	* // => true
	*
	* isKey('a.b', { a: { b: 2 } });
	* // => false
	*/
	function isKey(value, object) {
		if (Array.isArray(value)) return false;
		if (typeof value === "number" || typeof value === "boolean" || value == null || isSymbol(value)) return true;
		return typeof value === "string" && (regexIsPlainProp.test(value) || !regexIsDeepProp.test(value)) || object != null && hasOwn(object, value);
	}
	// node_modules/es-toolkit/dist/_internal/isUnsafeToWriteProperty.mjs
	/**
	* Checks if a property key is unsafe to write to.
	*
	* Writing through `__proto__`, `constructor`, or `prototype` can reach
	* `Object.prototype` and pollute every object, so write paths like `set`,
	* `update`, and `zipObjectDeep` abort when a path segment matches one of
	* these keys, matching lodash's behavior.
	*
	* Read paths like `get` use `isUnsafeProperty` instead, which only blocks
	* `__proto__`; lodash keeps reads of `constructor` and `prototype`
	* unrestricted. `unset` applies this check to every key but the last one.
	*
	* @param key - The property key to check
	* @returns `true` if the property is unsafe to write to, `false` otherwise
	* @internal
	*/
	function isUnsafeToWriteProperty(key) {
		return key === "__proto__" || key === "constructor" || key === "prototype";
	}
	// node_modules/es-toolkit/dist/compat/_internal/assignValue.mjs
	var assignValue = (object, key, value) => {
		const objValue = object[key];
		if (!(hasOwn(object, key) && eq(objValue, value)) || value === void 0 && !(key in object)) object[key] = value;
	};
	// node_modules/es-toolkit/dist/compat/object/updateWith.mjs
	/**
	* Updates the value at the specified path of the given object using an updater function and a customizer.
	* If any part of the path does not exist, it will be created.
	*
	* @template T - The type of the object.
	* @template R - The type of the return value.
	* @param obj - The object to modify.
	* @param path - The path of the property to update.
	* @param updater - The function to produce the updated value.
	* @param customizer - The function to customize the update process.
	* @returns The modified object.
	*
	* @example
	* const object = { 'a': [{ 'b': { 'c': 3 } }] };
	* updateWith(object, 'a[0].b.c', (n) => n * n);
	* // => { 'a': [{ 'b': { 'c': 9 } }] }
	*/
	function updateWith(obj, path, updater, customizer) {
		if (obj == null && !isObject(obj)) return obj;
		let resolvedPath;
		if (isKey(path, obj)) resolvedPath = [path];
		else if (Array.isArray(path)) resolvedPath = path;
		else resolvedPath = toPath(path);
		const updateValue = updater(get(obj, resolvedPath));
		let current = obj;
		for (let i = 0; i < resolvedPath.length && current != null; i++) {
			const key = toKey(resolvedPath[i]);
			if (isUnsafeToWriteProperty(key)) return obj;
			let newValue;
			if (i === resolvedPath.length - 1) newValue = updateValue;
			else {
				const objValue = current[key];
				const customizerResult = customizer === null || customizer === void 0 ? void 0 : customizer(objValue, key, obj);
				newValue = customizerResult !== void 0 ? customizerResult : isObject(objValue) ? objValue : isIndex(resolvedPath[i + 1]) ? [] : {};
			}
			assignValue(current, key, newValue);
			current = current[key];
		}
		return obj;
	}
	// node_modules/es-toolkit/dist/compat/object/set.mjs
	/**
	* Sets the value at the specified path of the given object. If any part of the path does not exist, it will be created.
	*
	* @template T - The type of the object.
	* @param obj - The object to modify.
	* @param path - The path of the property to set.
	* @param value - The value to set.
	* @returns The modified object.
	*
	* @example
	* // Set a value in a nested object
	* const obj = { a: { b: { c: 3 } } };
	* set(obj, 'a.b.c', 4);
	* console.log(obj.a.b.c); // 4
	*
	* @example
	* // Set a value in an array
	* const arr = [1, 2, 3];
	* set(arr, 1, 4);
	* console.log(arr[1]); // 4
	*
	* @example
	* // Create non-existent path and set value
	* const obj = {};
	* set(obj, 'a.b.c', 4);
	* console.log(obj); // { a: { b: { c: 4 } } }
	*/
	function set(obj, path, value) {
		return updateWith(obj, path, () => value, () => void 0);
	}
	// node_modules/es-toolkit/dist/compat/function/debounce.mjs
	function debounce$2(func, debounceMs = 0, options = {}) {
		if (typeof options !== "object") options = {};
		const { leading = false, trailing = true, maxWait } = options;
		const edges = Array(2);
		if (leading) edges[0] = "leading";
		if (trailing) edges[1] = "trailing";
		let result = void 0;
		let pendingAt = null;
		const _debounced = debounce$1(function(...args) {
			result = func.apply(this, args);
			pendingAt = null;
		}, debounceMs, { edges });
		const debounced = function(...args) {
			if (maxWait != null) {
				if (pendingAt === null) pendingAt = Date.now();
				if (Date.now() - pendingAt >= maxWait) {
					if (leading || trailing) result = func.apply(this, args);
					pendingAt = Date.now();
					_debounced.cancel();
					_debounced.schedule();
					return result;
				}
			}
			_debounced.apply(this, args);
			return result;
		};
		const flush = () => {
			_debounced.flush();
			return result;
		};
		debounced.cancel = _debounced.cancel;
		debounced.flush = flush;
		return debounced;
	}
	// node_modules/es-toolkit/dist/compat/_internal/baseClone.mjs
	/**
	* A copy of `clone` from `es-toolkit/object` that does not rely on `AggregateError`,
	* which is not available on ES2015 engines, so that `es-toolkit/compat` runs on Node.js 6
	* without changing the main library.
	*
	* @template T - The type of the value.
	* @param obj - The value to clone.
	* @returns A shallow clone of the given value.
	*/
	function baseClone(obj) {
		if (isPrimitive(obj)) return obj;
		if (Array.isArray(obj) || isTypedArray$1(obj) || obj instanceof ArrayBuffer || typeof SharedArrayBuffer !== "undefined" && obj instanceof SharedArrayBuffer) return obj.slice(0);
		const prototype = Object.getPrototypeOf(obj);
		if (prototype == null) return Object.assign(Object.create(prototype), obj);
		const Constructor = prototype.constructor;
		if (obj instanceof Date || obj instanceof Map || obj instanceof Set) return new Constructor(obj);
		if (obj instanceof RegExp) {
			const newRegExp = new Constructor(obj);
			newRegExp.lastIndex = obj.lastIndex;
			return newRegExp;
		}
		if (obj instanceof DataView) return new Constructor(obj.buffer.slice(0));
		if (obj instanceof Error) {
			let newError;
			if (typeof AggregateError !== "undefined" && obj instanceof AggregateError) newError = new Constructor(obj.errors, obj.message, { cause: obj.cause });
			else newError = new Constructor(obj.message, { cause: obj.cause });
			newError.stack = obj.stack;
			Object.assign(newError, obj);
			return newError;
		}
		if (typeof File !== "undefined" && obj instanceof File) return new Constructor([obj], obj.name, {
			type: obj.type,
			lastModified: obj.lastModified
		});
		if (typeof obj === "object") {
			const newObject = Object.create(prototype);
			return Object.assign(newObject, obj);
		}
		return obj;
	}
	// node_modules/es-toolkit/dist/compat/object/mergeWith.mjs
	/**
	* Merges the properties of one or more source objects into the target object using a customizer function.
	*
	* This function performs a deep merge, recursively merging nested objects and arrays.
	* If a property in the source object is an array or object and the corresponding property in the target object is also an array or object, they will be merged.
	* If a property in the source object is `undefined`, it will not overwrite a defined property in the target object.
	*
	* You can provide a custom `merge` function to control how properties are merged. The `merge` function is called for each property that is being merged and receives the following arguments:
	*
	* - `targetValue`: The current value of the property in the target object.
	* - `sourceValue`: The value of the property in the source object.
	* - `key`: The key of the property being merged.
	* - `target`: The target object.
	* - `source`: The source object.
	* - `stack`: A `Map` used to keep track of objects that have already been processed to handle circular references.
	*
	* The `merge` function should return the value to be set in the target object. If it returns `undefined`, a default deep merge will be applied for arrays and objects.
	*
	* The function can handle multiple source objects and will merge them all into the target object.
	*
	* @param object - The target object into which the source object properties will be merged. This object is modified in place.
	* @param otherArgs - Additional source objects to merge into the target object, including the custom `merge` function.
	* @returns The updated target object with properties from the source object(s) merged in.
	*
	* @example
	* const target = { a: 1, b: 2 };
	* const source = { b: 3, c: 4 };
	*
	* mergeWith(target, source, (targetValue, sourceValue) => {
	*   if (typeof targetValue === 'number' && typeof sourceValue === 'number') {
	*     return targetValue + sourceValue;
	*   }
	* });
	* // Returns { a: 1, b: 5, c: 4 }
	* @example
	* const target = { a: [1], b: [2] };
	* const source = { a: [3], b: [4] };
	*
	* const result = mergeWith(target, source, (objValue, srcValue) => {
	*   if (Array.isArray(objValue)) {
	*     return objValue.concat(srcValue);
	*   }
	* });
	*
	* expect(result).toEqual({ a: [1, 3], b: [2, 4] });
	*/
	function mergeWith(object, ...otherArgs) {
		const sources = otherArgs.slice(0, -1);
		const merge = otherArgs[otherArgs.length - 1];
		let result = object;
		for (let i = 0; i < sources.length; i++) {
			const source = sources[i];
			result = mergeWithDeep(result, source, merge, /* @__PURE__ */ new Map());
		}
		return result;
	}
	function mergeWithDeep(target, source, merge, stack) {
		if (isPrimitive(target)) target = Object(target);
		if (source == null || typeof source !== "object") return target;
		if (stack.has(source)) return baseClone(stack.get(source));
		stack.set(source, target);
		if (Array.isArray(source)) {
			source = source.slice();
			for (let i = 0; i < source.length; i++) if (!(i in source)) source[i] = void 0;
		}
		const sourceKeys = [...Object.keys(source), ...getSymbols(source)];
		for (let i = 0; i < sourceKeys.length; i++) {
			const key = sourceKeys[i];
			if (isUnsafeProperty(key)) continue;
			let sourceValue = source[key];
			let targetValue = target[key];
			if (isArguments(sourceValue)) sourceValue = Object.assign({}, sourceValue);
			if (isArguments(targetValue)) targetValue = Object.assign({}, targetValue);
			if (isBuffer$1(sourceValue)) sourceValue = cloneDeep(sourceValue);
			if (Array.isArray(sourceValue)) {
				if (Array.isArray(targetValue)) {
					const cloned = [];
					const targetKeys = Reflect.ownKeys(targetValue);
					for (let i = 0; i < targetKeys.length; i++) {
						const targetKey = targetKeys[i];
						cloned[targetKey] = targetValue[targetKey];
					}
					targetValue = cloned;
				} else if (isArrayLikeObject(targetValue)) {
					const cloned = [];
					for (let i = 0; i < targetValue.length; i++) cloned[i] = targetValue[i];
					targetValue = cloned;
				} else targetValue = [];
			}
			const merged = merge(targetValue, sourceValue, key, target, source, stack);
			if (merged !== void 0) target[key] = merged;
			else if (Array.isArray(sourceValue)) target[key] = mergeWithDeep(targetValue, sourceValue, merge, stack);
			else if (isObjectLike(targetValue) && isObjectLike(sourceValue) && (isPlainObject$1(targetValue) || isPlainObject$1(sourceValue) || isTypedArray(targetValue) || isTypedArray(sourceValue))) target[key] = mergeWithDeep(targetValue, sourceValue, merge, stack);
			else if (targetValue == null && isPlainObject$1(sourceValue)) target[key] = mergeWithDeep({}, sourceValue, merge, stack);
			else if (targetValue == null && isTypedArray(sourceValue)) target[key] = cloneDeep(sourceValue);
			else if (targetValue === void 0 || sourceValue !== void 0) target[key] = sourceValue;
		}
		return target;
	}
	// node_modules/es-toolkit/dist/compat/object/merge.mjs
	/**
	* Merges the properties of one or more source objects into the target object.
	*
	* This function performs a deep merge, recursively merging nested objects and arrays.
	* If a property in the source object is an array or object and the corresponding property in the target object is also an array or object, they will be merged.
	* If a property in the source object is `undefined`, it will not overwrite a defined property in the target object.
	*
	* The function can handle multiple source objects and will merge them all into the target object.
	*
	* @param object - The target object into which the source object properties will be merged. This object is modified in place.
	* @param sources - The source objects whose properties will be merged into the target object.
	* @returns The updated target object with properties from the source object(s) merged in.
	*
	* @example
	* const target = { a: 1, b: { x: 1, y: 2 } };
	* const source = { b: { y: 3, z: 4 }, c: 5 };
	*
	* const result = merge(target, source);
	* console.log(result);
	* // Output: { a: 1, b: { x: 1, y: 3, z: 4 }, c: 5 }
	*
	* @example
	* const target = { a: [1, 2], b: { x: 1 } };
	* const source = { a: [3], b: { y: 2 } };
	*
	* const result = merge(target, source);
	* console.log(result);
	* // Output: { a: [3], b: { x: 1, y: 2 } }
	*
	* @example
	* const target = { a: null };
	* const source = { a: [1, 2, 3] };
	*
	* const result = merge(target, source);
	* console.log(result);
	* // Output: { a: [1, 2, 3] }
	*/
	function merge(object, ...sources) {
		return mergeWith(object, ...sources, noop$2);
	}
	// node_modules/laravel-precognition/dist/form.js
	/**
	* Determine if the value is a file.
	*/
	var isFile$1 = (value) => typeof File !== "undefined" && value instanceof File || value instanceof Blob || typeof FileList !== "undefined" && value instanceof FileList && value.length > 0;
	/**
	* Determine if the payload has any files.
	*
	* @see https://github.com/inertiajs/inertia/blob/master/packages/core/src/files.ts
	*/
	var hasFiles$1 = (data) => {
		if (data instanceof FormData) return true;
		return isFile$1(data) || typeof data === "object" && data !== null && Object.values(data).some((value) => hasFiles$1(value));
	};
	// node_modules/laravel-precognition/dist/http/errors.js
	/**
	* Error thrown when the server responds with a 4xx or 5xx status code.
	*/
	var HttpResponseError$1 = class extends Error {
		response;
		constructor(response) {
			super(`HTTP error ${response.status}`);
			this.name = "HttpResponseError";
			this.response = response;
		}
	};
	/**
	* Error thrown when a request is cancelled/aborted.
	*/
	var HttpCancelledError$1 = class extends Error {
		constructor(message = "Request was cancelled") {
			super(message);
			this.name = "HttpCancelledError";
		}
	};
	/**
	* Error thrown when a network error occurs (e.g., no connection).
	*/
	var HttpNetworkError$1 = class extends Error {
		constructor(message = "Network error") {
			super(message);
			this.name = "HttpNetworkError";
		}
	};
	// node_modules/laravel-precognition/dist/http/url.js
	/**
	* Build a query string from params.
	*/
	function buildQueryString(params) {
		const searchParams = new URLSearchParams();
		Object.entries(params).forEach(([key, value]) => {
			if (value === void 0 || value === null) return;
			if (Array.isArray(value)) value.forEach((item) => searchParams.append(`${key}[]`, String(item)));
			else if (typeof value === "object") searchParams.append(key, JSON.stringify(value));
			else searchParams.append(key, String(value));
		});
		return searchParams.toString();
	}
	/**
	* Build the full URL with base URL and query params.
	*/
	function buildUrl(url, baseURL, params) {
		if (baseURL && !url.startsWith("http://") && !url.startsWith("https://")) url = baseURL.replace(/\/$/, "") + "/" + url.replace(/^\//, "");
		if (params && Object.keys(params).length > 0) {
			const queryString = buildQueryString(params);
			if (queryString) url += (url.includes("?") ? "&" : "?") + queryString;
		}
		return url;
	}
	// node_modules/laravel-precognition/dist/http/fetchClient.js
	/**
	* Get the X-Requested-With header from Laravel's bootstrap config if available.
	*/
	function getAjaxHeader() {
		if (typeof window === "undefined") return null;
		return window.axios?.defaults?.headers?.common?.["X-Requested-With"] ?? null;
	}
	/**
	* Convert data to FormData recursively.
	*/
	function toFormData(data, formData = new FormData(), parentKey = null) {
		for (const key in data) if (Object.prototype.hasOwnProperty.call(data, key)) appendToFormData(formData, parentKey ? `${parentKey}[${key}]` : key, data[key]);
		return formData;
	}
	function appendToFormData(formData, key, value) {
		if (Array.isArray(value)) return value.forEach((val, index) => appendToFormData(formData, `${key}[${index}]`, val));
		else if (value instanceof Date) return formData.append(key, value.toISOString());
		else if (typeof File !== "undefined" && value instanceof File) return formData.append(key, value, value.name);
		else if (value instanceof Blob) return formData.append(key, value);
		else if (typeof value === "boolean") return formData.append(key, value ? "1" : "0");
		else if (typeof value === "string") return formData.append(key, value);
		else if (typeof value === "number") return formData.append(key, `${value}`);
		else if (typeof value === "bigint") return formData.append(key, value.toString());
		else if (value === null || value === void 0) return formData.append(key, "");
		toFormData(value, formData, key);
	}
	/**
	* Prepare the request body.
	*/
	function prepareBody(data, headers, serialize) {
		if (data === void 0 || data === null) return;
		if (data instanceof FormData) return data;
		if (typeof data === "object" && hasFiles$1(data)) return toFormData(data);
		if (typeof data === "object" || headers["Content-Type"]?.includes("application/json")) return serialize(data);
		return String(data);
	}
	/**
	* Parse response headers into a plain object.
	*/
	function parseHeaders$1(headers) {
		const result = {};
		headers.forEach((value, key) => {
			result[key.toLowerCase()] = value;
		});
		return result;
	}
	/**
	* Create a fetch-based HTTP client.
	*/
	function createFetchClient(options = {}) {
		let xsrfCookieName = options.xsrfCookieName ?? "XSRF-TOKEN";
		let xsrfHeaderName = options.xsrfHeaderName ?? "X-XSRF-TOKEN";
		let serializer = options.serializer ?? JSON.stringify;
		function getXsrfToken() {
			if (typeof document === "undefined") return null;
			const match = document.cookie.match(new RegExp("(^|;\\s*)" + xsrfCookieName + "=([^;]*)"));
			return match ? decodeURIComponent(match[2]) : null;
		}
		return {
			setXsrfCookieName(name) {
				xsrfCookieName = name;
			},
			setXsrfHeaderName(name) {
				xsrfHeaderName = name;
			},
			setSerializer(callback) {
				serializer = callback;
			},
			async request(config) {
				const url = buildUrl(config.url, config.baseURL, config.params);
				const method = config.method.toUpperCase();
				const headers = {};
				const ajaxHeader = getAjaxHeader();
				if (ajaxHeader) headers["X-Requested-With"] = ajaxHeader;
				if (config.data !== void 0 && !["GET", "DELETE"].includes(method)) {
					if (!(config.data instanceof FormData) && !hasFiles$1(config.data)) headers["Content-Type"] = "application/json";
				}
				if (config.headers) Object.entries(config.headers).forEach(([key, value]) => {
					if (value !== void 0) headers[key] = String(value);
				});
				const xsrfToken = getXsrfToken();
				if (xsrfToken && ![
					"GET",
					"HEAD",
					"OPTIONS"
				].includes(method)) headers[xsrfHeaderName] = xsrfToken;
				let signal = config.signal;
				let timeoutId;
				const timeout = config.timeout ?? 3e4;
				if (timeout > 0 && !signal) {
					const controller = new AbortController();
					signal = controller.signal;
					timeoutId = setTimeout(() => controller.abort(), timeout);
				}
				const body = ["GET", "DELETE"].includes(method) ? void 0 : prepareBody(config.data, headers, serializer);
				if (body instanceof FormData) delete headers["Content-Type"];
				try {
					const response = await fetch(url, {
						method,
						headers,
						body,
						signal,
						credentials: config.credentials ?? "same-origin"
					});
					if (timeoutId) clearTimeout(timeoutId);
					let data;
					if (response.headers.get("content-type")?.includes("application/json")) data = await response.json();
					else data = await response.text();
					const httpResponse = {
						status: response.status,
						data,
						headers: parseHeaders$1(response.headers)
					};
					if (!response.ok) throw new HttpResponseError$1(httpResponse);
					return httpResponse;
				} catch (error) {
					if (timeoutId) clearTimeout(timeoutId);
					if (error instanceof HttpResponseError$1) throw error;
					if (error instanceof DOMException && error.name === "AbortError") throw new HttpCancelledError$1();
					if (error instanceof TypeError) throw new HttpNetworkError$1(error.message);
					throw error;
				}
			}
		};
	}
	/**
	* Default fetch HTTP client instance.
	*/
	var fetchHttpClient = createFetchClient();
	// node_modules/laravel-precognition/dist/client.js
	/**
	* The configured HTTP client.
	*/
	var httpClient$1 = fetchHttpClient;
	/**
	* The configured base URL.
	*/
	var baseURL = void 0;
	/**
	* The configured default timeout.
	*/
	var timeout = void 0;
	/**
	* The configured credentials mode.
	*/
	var credentials = "same-origin";
	/**
	* The request fingerprint resolver.
	*/
	var requestFingerprintResolver = (config) => `${config.method}:${config.baseURL ?? baseURL ?? ""}${config.url}`;
	/**
	* The precognition success resolver.
	*/
	var successResolver = (response) => response.status === 204 && response.headers["precognition-success"] === "true";
	/**
	* The abort controller cache.
	*/
	var abortControllers = {};
	/**
	* The precognitive HTTP client instance.
	*/
	var client = {
		get: (url, data = {}, config = {}) => request(mergeConfig("get", url, data, config)),
		post: (url, data = {}, config = {}) => request(mergeConfig("post", url, data, config)),
		patch: (url, data = {}, config = {}) => request(mergeConfig("patch", url, data, config)),
		put: (url, data = {}, config = {}) => request(mergeConfig("put", url, data, config)),
		delete: (url, data = {}, config = {}) => request(mergeConfig("delete", url, data, config)),
		query: (url, data = {}, config = {}) => request(mergeConfig("query", url, data, config)),
		useHttpClient(newHttpClient) {
			httpClient$1 = newHttpClient;
			return client;
		},
		withBaseURL(url) {
			baseURL = url;
			return client;
		},
		withTimeout(duration) {
			timeout = duration;
			return client;
		},
		withCredentials(value) {
			credentials = typeof value === "string" ? value : value ? "include" : "omit";
			return client;
		},
		fingerprintRequestsUsing(callback) {
			requestFingerprintResolver = callback === null ? () => null : callback;
			return client;
		},
		determineSuccessUsing(callback) {
			successResolver = callback;
			return client;
		},
		withXsrfCookieName(name) {
			fetchHttpClient.setXsrfCookieName(name);
			return client;
		},
		withXsrfHeaderName(name) {
			fetchHttpClient.setXsrfHeaderName(name);
			return client;
		},
		withSerializer(callback) {
			fetchHttpClient.setSerializer(callback);
			return client;
		}
	};
	/**
	* Merge the client specified arguments with the provided configuration.
	*/
	var mergeConfig = (method, url, data, config) => ({
		url,
		method,
		...config,
		...["get", "delete"].includes(method) ? { params: merge({}, data, config?.params) } : { data: merge({}, data, config?.data) }
	});
	/**
	* Send and handle a new request.
	*/
	var request = (userConfig = {}) => {
		const config = [
			resolveConfig,
			abortMatchingRequests,
			refreshAbortController
		].reduce((config, callback) => callback(config), userConfig);
		if ((config.onBefore ?? (() => true))() === false) return Promise.resolve(null);
		(config.onStart ?? (() => null))();
		return httpClient$1.request({
			method: config.method,
			url: config.url,
			baseURL: config.baseURL ?? baseURL,
			data: config.data,
			params: config.params,
			headers: config.headers,
			signal: config.signal,
			timeout: config.timeout,
			credentials
		}).then(async (response) => {
			if (config.precognitive) validatePrecognitionResponse(response);
			const status = response.status;
			let payload = response;
			if (config.precognitive && config.onPrecognitionSuccess && successResolver(response)) payload = await Promise.resolve(config.onPrecognitionSuccess(response) ?? payload);
			if (config.onSuccess && isSuccess(status)) payload = await Promise.resolve(config.onSuccess(payload) ?? payload);
			return (resolveStatusHandler(config, status) ?? ((response) => response))(payload) ?? payload;
		}, (error) => {
			if (isNotServerGeneratedError(error)) return Promise.reject(error);
			const httpError = error;
			if (config.precognitive) validatePrecognitionResponse(httpError.response);
			return (resolveStatusHandler(config, httpError.response.status) ?? ((_, error) => Promise.reject(error)))(httpError.response, httpError);
		}).finally(config.onFinish ?? (() => null));
	};
	/**
	* Resolve the configuration.
	*/
	var resolveConfig = (config) => {
		const only = config.only ?? config.validate;
		return {
			...config,
			timeout: config.timeout ?? timeout,
			precognitive: config.precognitive !== false,
			fingerprint: typeof config.fingerprint === "undefined" ? requestFingerprintResolver(config, httpClient$1) : config.fingerprint,
			headers: {
				...config.headers,
				"Accept": "application/json",
				"Content-Type": resolveContentType(config),
				...config.precognitive !== false ? { Precognition: true } : {},
				...only ? { "Precognition-Validate-Only": Array.from(only).join() } : {}
			}
		};
	};
	/**
	* Determine if the status is successful.
	*/
	var isSuccess = (status) => status >= 200 && status < 300;
	/**
	* Abort an existing request with the same configured fingerprint.
	*/
	var abortMatchingRequests = (config) => {
		if (typeof config.fingerprint !== "string") return config;
		abortControllers[config.fingerprint]?.abort();
		delete abortControllers[config.fingerprint];
		return config;
	};
	/**
	* Create and configure the abort controller for a new request.
	*/
	var refreshAbortController = (config) => {
		if (typeof config.fingerprint !== "string" || config.signal || !config.precognitive) return config;
		abortControllers[config.fingerprint] = new AbortController();
		return {
			...config,
			signal: abortControllers[config.fingerprint].signal
		};
	};
	/**
	* Ensure that the response is a Precognition response.
	*/
	var validatePrecognitionResponse = (response) => {
		if (response.headers?.precognition !== "true") throw Error("Did not receive a Precognition response. Ensure you have the Precognition middleware in place for the route.");
	};
	/**
	* Determine if the error was not triggered by a server response.
	*/
	var isNotServerGeneratedError = (error) => {
		return !(error instanceof HttpResponseError$1) || typeof error.response?.status !== "number";
	};
	/**
	* Resolve the handler for the given HTTP response status.
	*/
	var resolveStatusHandler = (config, code) => ({
		401: config.onUnauthorized,
		403: config.onForbidden,
		404: config.onNotFound,
		409: config.onConflict,
		422: config.onValidationError,
		423: config.onLocked
	})[code];
	/**
	* Resolve the request's "Content-Type" header.
	*/
	var resolveContentType = (config) => config.headers?.["Content-Type"] ?? config.headers?.["Content-type"] ?? config.headers?.["content-type"] ?? (hasFiles$1(config.data) ? "multipart/form-data" : "application/json");
	// node_modules/laravel-precognition/dist/validator.js
	/**
	* Expand a wildcard path to concrete paths using the given data.
	*
	* Examples:
	* - 'users.*' with {users: [{name: 'A'}, {name: 'B'}]} => ['users.0', 'users.1']
	* - 'users.*.name' with {users: [{name: 'A'}, {name: 'B'}]} => ['users.0.name', 'users.1.name']
	* - 'author.*' with {author: {name: 'John', bio: 'Dev'}} => ['author.name', 'author.bio']
	*/
	var expandWildcardPaths = (pattern, data) => {
		if (!pattern.includes("*")) return [pattern];
		const parts = pattern.split(".");
		let paths = [""];
		for (const part of parts) if (part === "*") {
			const expanded = [];
			for (const path of paths) {
				const value = path ? get(data, path) : data;
				if (Array.isArray(value)) for (let index = 0; index < value.length; index++) expanded.push(path ? `${path}.${index}` : String(index));
				else if (value !== null && typeof value === "object") for (const key of Object.keys(value)) expanded.push(path ? `${path}.${key}` : key);
			}
			paths = expanded;
		} else paths = paths.map((path) => path ? `${path}.${part}` : part);
		return paths;
	};
	/**
	* Determine if a key matches the given pattern.
	*/
	var keyMatchesPattern = (key, pattern) => {
		if (!pattern.includes("*")) return key === pattern;
		return new RegExp("^" + pattern.replace(/\./g, "\\.").replace(/\*/g, "[^.]+") + "$").test(key);
	};
	/**
	* Omit entries from an object whose keys match the given patterns.
	*/
	var omitByPattern = (obj, patterns) => {
		return Object.fromEntries(Object.entries(obj).filter(([key]) => {
			return !patterns.some((pattern) => keyMatchesPattern(key, pattern));
		}));
	};
	var createValidator = (callback, initialData = {}) => {
		/**
		* Event listener state.
		*/
		const listeners = {
			errorsChanged: [],
			touchedChanged: [],
			validatingChanged: [],
			validatedChanged: []
		};
		/**
		* Validate files state.
		*/
		let validateFiles = false;
		/**
		* Processing validation state.
		*/
		let validating = false;
		/**
		* Set the validating inputs.
		*
		* Returns an array of listeners that should be invoked once all state
		* changes have taken place.
		*/
		const setValidating = (value) => {
			if (value !== validating) {
				validating = value;
				return listeners.validatingChanged;
			}
			return [];
		};
		/**
		* Inputs that have been validated.
		*/
		let validated = [];
		/**
		* Set the validated inputs.
		*
		* Returns an array of listeners that should be invoked once all state
		* changes have taken place.
		*/
		const setValidated = (value) => {
			const uniqueNames = [...new Set(value)];
			if (validated.length !== uniqueNames.length || !uniqueNames.every((name) => validated.includes(name))) {
				validated = uniqueNames;
				return listeners.validatedChanged;
			}
			return [];
		};
		/**
		* Valid validation state.
		*/
		const valid = () => validated.filter((name) => typeof errors[name] === "undefined");
		/**
		* Touched input state.
		*/
		let touched = [];
		/**
		* Set the touched inputs.
		*
		* Returns an array of listeners that should be invoked once all state
		* changes have taken place.
		*/
		const setTouched = (value) => {
			const uniqueNames = [...new Set(value)];
			if (touched.length !== uniqueNames.length || !uniqueNames.every((name) => touched.includes(name))) {
				touched = uniqueNames;
				return listeners.touchedChanged;
			}
			return [];
		};
		/**
		* Validation errors state.
		*/
		let errors = {};
		/**
		* Set the input errors.
		*
		* Returns an array of listeners that should be invoked once all state
		* changes have taken place.
		*/
		const setErrors = (value) => {
			const prepared = toValidationErrors(value);
			if (!isEqual(errors, prepared)) {
				errors = prepared;
				return listeners.errorsChanged;
			}
			return [];
		};
		/**
		* Forget the given input's errors.
		*
		* Returns an array of listeners that should be invoked once all state
		* changes have taken place.
		*/
		const forgetError = (name) => {
			const newErrors = { ...errors };
			delete newErrors[resolveName(name)];
			return setErrors(newErrors);
		};
		/**
		* Has errors state.
		*/
		const hasErrors = () => Object.keys(errors).length > 0;
		/**
		* Debouncing timeout state.
		*/
		let debounceTimeoutDuration = 1500;
		const setDebounceTimeout = (value) => {
			debounceTimeoutDuration = value;
			validator.cancel();
			validator = createValidator();
		};
		/**
		* The old data.
		*/
		let oldData = initialData;
		/**
		* The data currently being validated.
		*/
		let validatingData = null;
		/**
		* The old touched.
		*/
		let oldTouched = [];
		/**
		* The touched currently being validated.
		*/
		let validatingTouched = null;
		/**
		* Create a debounced validation callback.
		*/
		const createValidator = () => debounce$2((instanceConfig) => {
			callback({
				get: (url, data = {}, globalConfig = {}) => client.get(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data)),
				post: (url, data = {}, globalConfig = {}) => client.post(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data)),
				patch: (url, data = {}, globalConfig = {}) => client.patch(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data)),
				put: (url, data = {}, globalConfig = {}) => client.put(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data)),
				delete: (url, data = {}, globalConfig = {}) => client.delete(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data)),
				query: (url, data = {}, globalConfig = {}) => client.query(url, parseData(data), resolveConfig(globalConfig, instanceConfig, data))
			}).catch((error) => {
				if (error instanceof HttpCancelledError$1) return null;
				if (error instanceof HttpResponseError$1 && error.response?.status === 422) return null;
				return Promise.reject(error);
			});
		}, debounceTimeoutDuration, {
			leading: true,
			trailing: true
		});
		/**
		* Validator state.
		*/
		let validator = createValidator();
		/**
		* Resolve the configuration.
		*/
		const resolveConfig = (globalConfig, instanceConfig, data = {}) => {
			const config = {
				...globalConfig,
				...instanceConfig
			};
			const only = Array.from(config.only ?? config.validate ?? touched);
			return {
				...instanceConfig,
				...merge({}, globalConfig, instanceConfig),
				only,
				timeout: config.timeout ?? 5e3,
				onValidationError: (response, error) => {
					[...setValidated([...validated, ...only]), ...setErrors(merge(omitByPattern({ ...errors }, only), response.data.errors))].forEach((listener) => listener());
					return config.onValidationError ? config.onValidationError(response, error) : Promise.reject(error);
				},
				onSuccess: (response) => {
					setValidated([...validated, ...only]).forEach((listener) => listener());
					return config.onSuccess ? config.onSuccess(response) : response;
				},
				onPrecognitionSuccess: (response) => {
					[...setValidated([...validated, ...only]), ...setErrors(omitByPattern({ ...errors }, only))].forEach((listener) => listener());
					return config.onPrecognitionSuccess ? config.onPrecognitionSuccess(response) : response;
				},
				onBefore: () => {
					const hasWildcards = touched.some((name) => name.includes("*"));
					const expandedTouched = hasWildcards ? [...new Set(touched.flatMap((name) => expandWildcardPaths(name, data)))] : touched;
					if (config.onBeforeValidation && config.onBeforeValidation({
						data,
						touched: expandedTouched
					}, {
						data: oldData,
						touched: oldTouched
					}) === false) return false;
					if ((config.onBefore || (() => true))() === false) return false;
					if (hasWildcards) setTouched(expandedTouched).forEach((listener) => listener());
					validatingTouched = touched;
					validatingData = data;
					return true;
				},
				onStart: () => {
					setValidating(true).forEach((listener) => listener());
					(config.onStart ?? (() => null))();
				},
				onFinish: () => {
					setValidating(false).forEach((listener) => listener());
					oldTouched = validatingTouched;
					oldData = validatingData;
					validatingTouched = validatingData = null;
					(config.onFinish ?? (() => null))();
				}
			};
		};
		/**
		* Validate the given input.
		*/
		const validate = (name, value, config) => {
			if (typeof name === "undefined") {
				const only = Array.from(config?.only ?? config?.validate ?? []);
				setTouched([...touched, ...only]).forEach((listener) => listener());
				validator(config ?? {});
				return;
			}
			if (isFile$1(value) && !validateFiles) {
				console.warn("Precognition file validation is not active. Call the \"validateFiles\" function on your form to enable it.");
				return;
			}
			name = resolveName(name);
			if (name.includes("*") || get(oldData, name) !== value) {
				setTouched([name, ...touched]).forEach((listener) => listener());
				validator(config ?? {});
			}
		};
		/**
		* Parse the validated data.
		*/
		const parseData = (data) => validateFiles === false ? forgetFiles(data) : data;
		/**
		* The form validator instance.
		*/
		const form = {
			touched: () => touched,
			validate(name, value, config) {
				if (typeof name === "object" && !("target" in name)) {
					config = name;
					name = value = void 0;
				}
				validate(name, value, config);
				return form;
			},
			touch(input) {
				const inputs = Array.isArray(input) ? input : [resolveName(input)];
				setTouched([...touched, ...inputs]).forEach((listener) => listener());
				return form;
			},
			validating: () => validating,
			valid,
			errors: () => errors,
			hasErrors,
			setErrors(value) {
				setErrors(value).forEach((listener) => listener());
				return form;
			},
			forgetError(name) {
				forgetError(name).forEach((listener) => listener());
				return form;
			},
			defaults(data) {
				initialData = data;
				oldData = data;
				return form;
			},
			reset(...names) {
				if (names.length === 0) setTouched([]).forEach((listener) => listener());
				else {
					const newTouched = [...touched];
					names.forEach((name) => {
						if (newTouched.includes(name)) newTouched.splice(newTouched.indexOf(name), 1);
						set(oldData, name, get(initialData, name));
					});
					setTouched(newTouched).forEach((listener) => listener());
				}
				return form;
			},
			setTimeout(value) {
				setDebounceTimeout(value);
				return form;
			},
			on(event, callback) {
				listeners[event].push(callback);
				return form;
			},
			validateFiles() {
				validateFiles = true;
				return form;
			},
			withoutFileValidation() {
				validateFiles = false;
				return form;
			}
		};
		return form;
	};
	/**
	* Normalise the validation errors as Inertia formatted errors.
	*/
	var toSimpleValidationErrors = (errors) => {
		return Object.keys(errors).reduce((carry, key) => ({
			...carry,
			[key]: Array.isArray(errors[key]) ? errors[key][0] : errors[key]
		}), {});
	};
	/**
	* Normalise the validation errors as Laravel formatted errors.
	*/
	var toValidationErrors = (errors) => {
		return Object.keys(errors).reduce((carry, key) => ({
			...carry,
			[key]: typeof errors[key] === "string" ? [errors[key]] : errors[key]
		}), {});
	};
	/**
	* Resolve the input's "name" attribute.
	*/
	var resolveName = (name) => {
		return typeof name !== "string" ? name.target.name : name;
	};
	/**
	* Forget any files from the payload.
	*/
	var forgetFiles = (data) => {
		const newData = { ...data };
		Object.keys(newData).forEach((name) => {
			const value = newData[name];
			if (value === null) return;
			if (isFile$1(value)) {
				delete newData[name];
				return;
			}
			if (Array.isArray(value)) {
				newData[name] = Object.values(forgetFiles({ ...value }));
				return;
			}
			if (typeof value === "object") {
				newData[name] = forgetFiles(newData[name]);
				return;
			}
		});
		return newData;
	};
	// node_modules/@inertiajs/core/dist/index.js
	var Config = class {
		config = {};
		defaults;
		constructor(defaults) {
			this.defaults = defaults;
		}
		extend(defaults) {
			if (defaults) this.defaults = {
				...this.defaults,
				...defaults
			};
			return this;
		}
		replace(newConfig) {
			this.config = newConfig;
		}
		get(key) {
			return has(this.config, key) ? get(this.config, key) : get(this.defaults, key);
		}
		set(keyOrValues, value) {
			if (typeof keyOrValues === "string") set(this.config, keyOrValues, value);
			else Object.entries(keyOrValues).forEach(([key, val]) => {
				set(this.config, key, val);
			});
		}
	};
	var config$1 = new Config({
		form: {
			recentlySuccessfulDuration: 2e3,
			forceIndicesArrayFormatInFormData: true,
			withAllErrors: false
		},
		prefetch: {
			cacheFor: 3e4,
			hoverDelay: 75
		}
	});
	function debounce(fn, delay) {
		let timeoutID;
		const debounced = function(...args) {
			clearTimeout(timeoutID);
			timeoutID = setTimeout(() => fn.apply(this, args), delay);
		};
		debounced.cancel = () => clearTimeout(timeoutID);
		return debounced;
	}
	function fireEvent(name, options) {
		return document.dispatchEvent(new CustomEvent(`inertia:${name}`, options));
	}
	var fireBeforeEvent = (visit) => {
		return fireEvent("before", {
			cancelable: true,
			detail: { visit }
		});
	};
	var fireErrorEvent = (errors, { page: page2, visitId } = {}) => {
		return fireEvent("error", { detail: {
			errors,
			page: page2,
			visitId
		} });
	};
	var fireNetworkErrorEvent = (error) => {
		return fireEvent("networkError", {
			cancelable: true,
			detail: { error }
		});
	};
	var fireFinishEvent = (visit) => {
		return fireEvent("finish", { detail: { visit } });
	};
	var fireHttpExceptionEvent = (response) => {
		return fireEvent("httpException", {
			cancelable: true,
			detail: { response }
		});
	};
	var fireBeforeUpdateEvent = (page2) => {
		return fireEvent("beforeUpdate", { detail: { page: page2 } });
	};
	var fireNavigateEvent = (page2, { type, cached = false, visitId }) => {
		return fireEvent("navigate", { detail: {
			page: page2,
			type,
			cached,
			visitId
		} });
	};
	var fireClientVisitEvent = (page2, { replace, visitId }) => {
		return fireEvent("clientVisit", { detail: {
			page: page2,
			replace,
			visitId
		} });
	};
	var fireProgressEvent = (progress3) => {
		return fireEvent("progress", { detail: { progress: progress3 } });
	};
	var fireStartEvent = (visit) => {
		return fireEvent("start", { detail: { visit } });
	};
	var fireSuccessEvent = (page2, { visitId } = {}) => {
		return fireEvent("success", { detail: {
			page: page2,
			visitId
		} });
	};
	var firePrefetchedEvent = (response, visit) => {
		return fireEvent("prefetched", { detail: {
			fetchedAt: Date.now(),
			response,
			visit
		} });
	};
	var firePrefetchingEvent = (visit) => {
		return fireEvent("prefetching", { detail: { visit } });
	};
	var fireFlashEvent = (flash) => {
		return fireEvent("flash", { detail: { flash } });
	};
	var fireLocationEvent = (url, versionChange) => {
		return fireEvent("location", {
			cancelable: true,
			detail: {
				url,
				versionChange
			}
		});
	};
	var fireLiveEvent = (details) => {
		return fireEvent("live", {
			cancelable: true,
			detail: details
		});
	};
	var bigIntMarker = "$bigint";
	var replaceBigInt = (_key, value) => {
		if (typeof value === "bigint") return { [bigIntMarker]: value.toString() };
		return value;
	};
	var replaceBigIntWithDigits = (_key, value) => {
		if (typeof value === "bigint") return value.toString();
		return value;
	};
	function parsePage(text) {
		const page2 = JSON.parse(text);
		if (page2?.preserveBigIntegers === true && text.includes(`"${bigIntMarker}"`)) reviveBigIntegers(page2);
		return page2;
	}
	function reviveBigIntegers(value) {
		if (Array.isArray(value)) {
			for (let index = 0; index < value.length; index++) value[index] = reviveBigInteger(value[index]);
			return;
		}
		for (const key of Object.keys(value)) value[key] = reviveBigInteger(value[key]);
	}
	function reviveBigInteger(value) {
		if (value === null || typeof value !== "object") return value;
		if (typeof value[bigIntMarker] === "string") return BigInt(value[bigIntMarker]);
		reviveBigIntegers(value);
		return value;
	}
	function stringifyPage(page2) {
		return stringify(page2, () => ({
			...page2,
			preserveBigIntegers: true
		}), replaceBigInt);
	}
	function stringifyJson(value) {
		return stringify(value, () => value, replaceBigIntWithDigits);
	}
	function stringify(value, retryValue, replacer) {
		try {
			return JSON.stringify(value);
		} catch (error) {
			try {
				return JSON.stringify(retryValue(), replacer);
			} catch {
				throw error;
			}
		}
	}
	function containsBigInt(value, seen = /* @__PURE__ */ new WeakSet()) {
		if (typeof value === "bigint") return true;
		if (value === null || typeof value !== "object") return false;
		if (seen.has(value)) return false;
		seen.add(value);
		return (Array.isArray(value) ? value : Object.values(value)).some((nested) => containsBigInt(nested, seen));
	}
	var SessionStorage = class {
		static locationVisitKey = "inertiaLocationVisit";
		static set(key, value) {
			if (typeof window !== "undefined") window.sessionStorage.setItem(key, JSON.stringify(value));
		}
		static get(key) {
			if (typeof window !== "undefined") return JSON.parse(window.sessionStorage.getItem(key) || "null");
		}
		static merge(key, value) {
			const existing = this.get(key);
			if (existing === null) this.set(key, value);
			else this.set(key, {
				...existing,
				...value
			});
		}
		static remove(key) {
			if (typeof window !== "undefined") window.sessionStorage.removeItem(key);
		}
		static removeNested(key, nestedKey) {
			const existing = this.get(key);
			if (existing !== null) {
				delete existing[nestedKey];
				this.set(key, existing);
			}
		}
		static exists(key) {
			try {
				return this.get(key) !== null;
			} catch (error) {
				return false;
			}
		}
		static clear() {
			if (typeof window !== "undefined") window.sessionStorage.clear();
		}
	};
	var ivLength = 12;
	var encryptHistory = async (data) => {
		if (typeof window === "undefined") throw new Error("Unable to encrypt history");
		if (SessionStorage.exists(historySessionStorageKeys.iv)) {
			SessionStorage.remove(historySessionStorageKeys.key);
			SessionStorage.remove(historySessionStorageKeys.iv);
		}
		const key = await getOrCreateKey(await getKeyFromSessionStorage());
		if (!key) throw new Error("Unable to encrypt history");
		const iv = window.crypto.getRandomValues(new Uint8Array(ivLength));
		const encrypted = new Uint8Array(await encryptData(iv, key, data));
		const entry = new Uint8Array(iv.length + encrypted.length);
		entry.set(iv);
		entry.set(encrypted, iv.length);
		return entry.buffer;
	};
	var historySessionStorageKeys = {
		key: "historyKey",
		iv: "historyIv"
	};
	var decryptHistory = async (data) => {
		const storedKey = await getKeyFromSessionStorage();
		if (!storedKey) throw new Error("Unable to decrypt history");
		const entry = new Uint8Array(data);
		return await decryptData(entry.subarray(0, ivLength), storedKey, entry.subarray(ivLength));
	};
	var encryptData = async (iv, key, data) => {
		if (typeof window === "undefined") throw new Error("Unable to encrypt history");
		if (typeof window.crypto.subtle === "undefined") {
			console.warn("Encryption is not supported in this environment. SSL is required.");
			return Promise.resolve(data);
		}
		const textEncoder = new TextEncoder();
		const str = stringifyPage(data);
		const encoded = new Uint8Array(str.length * 3);
		const result = textEncoder.encodeInto(str, encoded);
		return window.crypto.subtle.encrypt({
			name: "AES-GCM",
			iv
		}, key, encoded.subarray(0, result.written));
	};
	var decryptData = async (iv, key, data) => {
		if (typeof window.crypto.subtle === "undefined") {
			console.warn("Decryption is not supported in this environment. SSL is required.");
			return Promise.resolve(data);
		}
		const decrypted = await window.crypto.subtle.decrypt({
			name: "AES-GCM",
			iv
		}, key, data);
		return parsePage(new TextDecoder().decode(decrypted));
	};
	var createKey = async () => {
		if (typeof window.crypto.subtle === "undefined") {
			console.warn("Encryption is not supported in this environment. SSL is required.");
			return Promise.resolve(null);
		}
		return window.crypto.subtle.generateKey({
			name: "AES-GCM",
			length: 256
		}, true, ["encrypt", "decrypt"]);
	};
	var saveKey = async (key) => {
		if (typeof window.crypto.subtle === "undefined") {
			console.warn("Encryption is not supported in this environment. SSL is required.");
			return Promise.resolve();
		}
		const keyData = await window.crypto.subtle.exportKey("raw", key);
		SessionStorage.set(historySessionStorageKeys.key, Array.from(new Uint8Array(keyData)));
	};
	var getOrCreateKey = async (key) => {
		if (key) return key;
		const newKey = await createKey();
		if (!newKey) return null;
		await saveKey(newKey);
		return newKey;
	};
	var getKeyFromSessionStorage = async () => {
		const stringKey = SessionStorage.get(historySessionStorageKeys.key);
		if (!stringKey) return null;
		return await window.crypto.subtle.importKey("raw", new Uint8Array(stringKey), {
			name: "AES-GCM",
			length: 256
		}, true, ["encrypt", "decrypt"]);
	};
	var HttpError = class extends Error {
		code;
		url;
		constructor(message, code, url) {
			super(url ? `${message} (${url})` : message);
			this.name = "HttpError";
			this.code = code;
			this.url = url;
		}
	};
	var HttpResponseError = class extends HttpError {
		response;
		constructor(message, response, url) {
			super(message, "ERR_HTTP_RESPONSE", url);
			this.name = "HttpResponseError";
			this.response = response;
		}
	};
	var HttpCancelledError = class extends HttpError {
		constructor(message = "Request was cancelled", url) {
			super(message, "ERR_CANCELLED", url);
			this.name = "HttpCancelledError";
		}
	};
	var HttpNetworkError = class extends HttpError {
		cause;
		constructor(message, url, cause) {
			super(message, "ERR_NETWORK", url);
			this.name = "HttpNetworkError";
			this.cause = cause;
		}
	};
	var isFormData = (value) => value instanceof FormData;
	function objectToFormData(source, form = new FormData(), parentKey = null, queryStringArrayFormat = "brackets") {
		source = source || {};
		for (const key in source) if (Object.prototype.hasOwnProperty.call(source, key)) append(form, composeKey(parentKey, key, "indices"), source[key], queryStringArrayFormat);
		return form;
	}
	function composeKey(parent, key, format) {
		if (!parent) return key;
		return format === "brackets" ? `${parent}[]` : `${parent}[${key}]`;
	}
	function append(form, key, value, format) {
		if (Array.isArray(value)) return Array.from(value.keys()).forEach((index) => append(form, composeKey(key, index.toString(), format), value[index], format));
		else if (value instanceof Date) return form.append(key, value.toISOString());
		else if (value instanceof File) return form.append(key, value, value.name);
		else if (value instanceof Blob) return form.append(key, value);
		else if (typeof value === "boolean") return form.append(key, value ? "1" : "0");
		else if (typeof value === "string") return form.append(key, value);
		else if (typeof value === "number") return form.append(key, `${value}`);
		else if (typeof value === "bigint") return form.append(key, value.toString());
		else if (value === null || value === void 0) return form.append(key, "");
		objectToFormData(value, form, key, format);
	}
	var stripTopLevelUndefined = (obj) => {
		const result = {};
		for (const key of Object.keys(obj)) if (obj[key] !== void 0) result[key] = obj[key];
		return result;
	};
	var objectsAreEqual = (obj1, obj2, excludeKeys) => {
		if (obj1 === obj2) return true;
		for (const key in obj1) {
			if (excludeKeys.includes(key)) continue;
			if (obj1[key] === obj2[key]) continue;
			if (!compareValues(obj1[key], obj2[key])) return false;
		}
		for (const key in obj2) {
			if (excludeKeys.includes(key)) continue;
			if (!(key in obj1)) return false;
		}
		return true;
	};
	var formDataAreEqual = (formData1, formData2) => {
		const entries1 = Array.from(formData1.entries());
		const entries2 = Array.from(formData2.entries());
		return entries1.length === entries2.length && entries1.every(([key, value], index) => key === entries2[index][0] && value === entries2[index][1]);
	};
	var compareValues = (value1, value2) => {
		if (isFormData(value1) || isFormData(value2)) return isFormData(value1) && isFormData(value2) && formDataAreEqual(value1, value2);
		if (value1 instanceof Date || value2 instanceof Date) return value1 instanceof Date && value2 instanceof Date && value1.getTime() === value2.getTime();
		if (value1 === null || value2 === null || Array.isArray(value1) !== Array.isArray(value2)) return value1 === value2;
		switch (typeof value1) {
			case "object": return objectsAreEqual(value1, value2, []);
			case "function": return value1.toString() === value2.toString();
			default: return value1 === value2;
		}
	};
	var setPathPreservingIdentity = (target, path, value) => {
		const keys = toPath(path);
		if (keys.length === 0) return target;
		const copyAlongPath = (node, depth) => {
			if (depth === keys.length) return value;
			const key = keys[depth];
			const copy = Array.isArray(node) ? [...node] : node && typeof node === "object" ? { ...node } : /^(?:0|[1-9]\d*)$/.test(key) ? [] : {};
			copy[key] = copyAlongPath(node?.[key], depth + 1);
			return copy;
		};
		return copyAlongPath(target, 0);
	};
	var isPathOrSubPath = (path, candidate) => {
		return path === candidate || path.startsWith(`${candidate}.`);
	};
	var partialReloadRequestsProp = (visit, prop) => {
		const { only, except } = visit;
		if (only.length === 0 && except.length === 0) return false;
		if (only.length > 0 && !only.some((candidate) => isPathOrSubPath(prop, candidate))) return false;
		if (except.length > 0 && except.some((candidate) => isPathOrSubPath(prop, candidate))) return false;
		return true;
	};
	var visitRefreshesProp = (visit, prop) => {
		const only = visit.only.concat(visit.reset);
		const { except } = visit;
		if (only.length === 0 && except.length === 0) return true;
		if (only.length > 0 && !only.some((candidate) => isRelatedPath(prop, candidate))) return false;
		if (except.length > 0 && except.some((candidate) => isPathOrSubPath(prop, candidate))) return false;
		return true;
	};
	var isRelatedPath = (path, candidate) => {
		return isPathOrSubPath(path, candidate) || isPathOrSubPath(candidate, path);
	};
	var isFile = (value) => typeof File !== "undefined" && value instanceof File || value instanceof Blob || typeof FileList !== "undefined" && value instanceof FileList && value.length > 0;
	function hasFiles(data) {
		return isFile(data) || data instanceof FormData && Array.from(data.values()).some((value) => hasFiles(value)) || typeof data === "object" && data !== null && Object.values(data).some((value) => hasFiles(value));
	}
	function hasIndices(url) {
		return /\[\d+\]/.test(decodeURIComponent(url.search));
	}
	function parse(query) {
		if (!query || query === "?") return {};
		const result = {};
		query.replace(/^\?/, "").split("&").filter(Boolean).forEach((segment) => {
			const [rawKey, rawValue] = splitPair(segment);
			set2(result, decode(rawKey), decode(rawValue));
		});
		return result;
	}
	function stringify2(data, arrayFormat) {
		const pairs = [];
		build(data, "", pairs, arrayFormat);
		return pairs.length ? "?" + pairs.join("&") : "";
	}
	function splitPair(pair) {
		const index = pair.indexOf("=");
		return index === -1 ? [pair, ""] : [pair.substring(0, index), pair.substring(index + 1)];
	}
	function decode(value) {
		return decodeURIComponent(value.replace(/\+/g, " "));
	}
	function set2(target, key, value) {
		const keys = parseKey(key);
		if (keys.some((k) => k === "__proto__")) return;
		let current = target;
		while (keys.length > 1) {
			const segment = keys.shift();
			const nextIsArrayPush = keys[0] === "";
			if (typeof current[segment] !== "object" || current[segment] === null) current[segment] = nextIsArrayPush ? [] : {};
			current = current[segment];
		}
		const final = keys.shift();
		if (final === "" && Array.isArray(current)) current.push(value);
		else current[final] = value;
	}
	function parseKey(key) {
		const segments = [];
		const base = key.split("[")[0];
		if (base) segments.push(base);
		let match;
		const pattern = /\[([^\]]*)\]/g;
		while ((match = pattern.exec(key)) !== null) segments.push(match[1]);
		return segments;
	}
	function build(value, prefix, pairs, arrayFormat) {
		if (value === void 0) return;
		if (value === null) {
			pairs.push(`${prefix}=`);
			return;
		}
		if (Array.isArray(value)) {
			value.forEach((item, index) => {
				build(item, arrayFormat === "indices" ? `${prefix}[${index}]` : `${prefix}[]`, pairs, arrayFormat);
			});
			return;
		}
		if (typeof value === "object") {
			Object.keys(value).forEach((key) => {
				build(value[key], prefix ? `${prefix}[${key}]` : key, pairs, arrayFormat);
			});
			return;
		}
		pairs.push(`${prefix}=${encodeURIComponent(String(value))}`);
	}
	function hrefToUrl(href) {
		return new URL(href.toString(), typeof window === "undefined" ? void 0 : window.location.toString());
	}
	var transformUrlAndData = (href, data, method, forceFormData, queryStringArrayFormat) => {
		let url = typeof href === "string" ? hrefToUrl(href) : href;
		if ((hasFiles(data) || forceFormData) && !isFormData(data)) {
			if (config$1.get("form.forceIndicesArrayFormatInFormData")) queryStringArrayFormat = "indices";
			data = objectToFormData(data, new FormData(), null, queryStringArrayFormat);
		}
		if (isFormData(data)) return [url, data];
		const [_href, _data] = mergeDataIntoQueryString(method, url, data, queryStringArrayFormat);
		return [hrefToUrl(_href), _data];
	};
	function mergeDataIntoQueryString(method, href, data, qsArrayFormat = "brackets") {
		const hasDataForQueryString = method === "get" && !isFormData(data) && Object.keys(data).length > 0;
		const hasHost = urlHasProtocol(href.toString());
		const hasAbsolutePath = hasHost || href.toString().startsWith("/") || href.toString() === "";
		const hasRelativePath = !hasAbsolutePath && !href.toString().startsWith("#") && !href.toString().startsWith("?");
		const hasRelativePathWithDotPrefix = /^[.]{1,2}([/]|$)/.test(href.toString());
		const hasSearch = href.toString().includes("?") || hasDataForQueryString;
		const hasHash = href.toString().includes("#");
		const isServer3 = typeof window === "undefined";
		const url = new URL(href.toString(), isServer3 ? "http://localhost" : window.location.toString());
		if (hasDataForQueryString) {
			const arrayFormat = hasIndices(url) ? "indices" : qsArrayFormat;
			url.search = stringify2({
				...parse(url.search),
				...data
			}, arrayFormat);
		}
		return [[
			hasHost ? `${url.protocol}//${url.host}` : "",
			hasAbsolutePath ? url.pathname : "",
			hasRelativePath ? url.pathname.substring(isServer3 && !hasRelativePathWithDotPrefix ? 1 : 0) : "",
			hasSearch ? url.search : "",
			hasHash ? url.hash : ""
		].join(""), hasDataForQueryString ? {} : data];
	}
	function urlWithoutHash(url) {
		url = new URL(url.href);
		url.hash = "";
		return url;
	}
	var setHashIfSameUrl = (originUrl, destinationUrl) => {
		if (originUrl.hash && !destinationUrl.hash && urlWithoutHash(originUrl).href === destinationUrl.href) destinationUrl.hash = originUrl.hash;
	};
	var isSameUrlWithoutHash = (url1, url2) => {
		return urlWithoutHash(url1).href === urlWithoutHash(url2).href;
	};
	var isSameUrlWithoutQueryOrHash = (url1, url2) => {
		return url1.origin === url2.origin && url1.pathname === url2.pathname;
	};
	function isUrlMethodPair(href) {
		return href !== null && typeof href === "object" && href !== void 0 && "url" in href && "method" in href;
	}
	function isSameOrigin(url) {
		return new URL(url, window.location.href).origin === window.location.origin;
	}
	function urlHasProtocol(url) {
		return /^([a-z][a-z0-9+.-]*:)?\/\/[^/]/i.test(url);
	}
	var activeVisits = /* @__PURE__ */ new Map();
	var listeners = /* @__PURE__ */ new Set();
	var pendingDeferredProps = null;
	var notify = () => {
		listeners.forEach((listener) => listener());
	};
	var trackPropRefresh = (visit) => {
		if (typeof window === "undefined" || visit.prefetch) return;
		if (!isSameUrlWithoutQueryOrHash(visit.url, window.location)) return;
		activeVisits.set(visit.id, {
			only: visit.only,
			except: visit.except,
			reset: visit.reset
		});
		notify();
	};
	var setPendingDeferredProps = (props, deferredProps) => {
		if (typeof window === "undefined") return;
		const missing = Object.values(deferredProps ?? {}).flat().filter((prop) => get(props, prop) === void 0);
		if (missing.length === 0) {
			clearPendingDeferredProps();
			return;
		}
		pendingDeferredProps = {
			only: missing,
			except: [],
			reset: []
		};
		notify();
	};
	var clearPendingDeferredProps = () => {
		if (pendingDeferredProps === null) return;
		pendingDeferredProps = null;
		notify();
	};
	var untrackPropRefresh = (visit) => {
		if (activeVisits.delete(visit.id)) notify();
	};
	var propRefreshes = {
		isRefreshing(prop) {
			for (const visit of activeVisits.values()) if (visitRefreshesProp(visit, prop)) return true;
			return pendingDeferredProps !== null && visitRefreshesProp(pendingDeferredProps, prop);
		},
		onChange(listener) {
			listeners.add(listener);
			return () => {
				listeners.delete(listener);
			};
		}
	};
	var conversionMap = {
		ms: 1,
		s: 1e3,
		m: 6e4,
		h: 36e5,
		d: 864e5
	};
	var timeToMs = (time) => {
		if (typeof time === "number") return time;
		for (const [unit, conversion] of Object.entries(conversionMap)) if (time.endsWith(unit)) return parseFloat(time) * conversion;
		return parseInt(time);
	};
	var PrefetchedRequests = class {
		cached = [];
		inFlightRequests = [];
		removalTimers = [];
		currentUse = null;
		add(params, sendFunc, { cacheFor, cacheTags }) {
			if (this.findInFlight(params)) return Promise.resolve();
			const existing = this.findCached(params);
			if (!params.fresh && existing && existing.staleTimestamp > Date.now()) return Promise.resolve();
			const [stale, prefetchExpiresIn] = this.extractStaleValues(cacheFor);
			let cancelled = false;
			const promise = new Promise((resolve, reject) => {
				sendFunc({
					...params,
					onCancel: () => {
						cancelled = true;
						this.remove(params);
						this.removeFromInFlight(params.id);
						params.onCancel();
						reject(new HttpCancelledError());
					},
					onError: (error) => {
						this.remove(params);
						params.onError(error);
						reject(error);
					},
					onPrefetching(visitParams) {
						params.onPrefetching(visitParams);
					},
					onPrefetched(response, visit) {
						params.onPrefetched(response, visit);
					},
					onPrefetchResponse(response) {
						resolve(response);
					},
					onPrefetchError: (error) => {
						this.removeFromInFlight(params.id);
						reject(error);
					}
				});
			}).then((response) => {
				if (!this.isInFlight(params.id)) return response;
				this.remove(params);
				const pageResponse = response.getPageResponse();
				page$1.mergeOncePropsIntoResponse(pageResponse);
				this.cached.push({
					params: { ...params },
					staleTimestamp: Date.now() + stale,
					expiresAt: Date.now() + prefetchExpiresIn,
					response: promise,
					singleUse: prefetchExpiresIn === 0,
					timestamp: Date.now(),
					inFlight: false,
					tags: Array.isArray(cacheTags) ? cacheTags : [cacheTags]
				});
				const oncePropExpiresIn = this.getShortestOncePropTtl(pageResponse);
				this.scheduleForRemoval(params, oncePropExpiresIn ? Math.min(prefetchExpiresIn, oncePropExpiresIn) : prefetchExpiresIn);
				this.removeFromInFlight(params.id);
				response.handlePrefetch();
				return response;
			});
			if (!cancelled) this.inFlightRequests.push({
				params: { ...params },
				response: promise,
				staleTimestamp: null,
				inFlight: true
			});
			return promise.catch((error) => {
				this.removeFromInFlight(params.id);
				if (!(error instanceof HttpCancelledError)) throw error;
			});
		}
		removeAll() {
			this.cached = [];
			this.inFlightRequests = [];
			this.removalTimers.forEach((removalTimer) => {
				clearTimeout(removalTimer.timer);
			});
			this.removalTimers = [];
		}
		removeByTags(tags) {
			this.cached = this.cached.filter((prefetched) => {
				return !prefetched.tags.some((tag) => tags.includes(tag));
			});
		}
		remove(params) {
			this.cached = this.cached.filter((prefetched) => {
				return !this.paramsAreEqual(prefetched.params, params);
			});
			this.clearTimer(params);
		}
		isInFlight(visitId) {
			return this.inFlightRequests.some((prefetching) => prefetching.params.id === visitId);
		}
		removeFromInFlight(visitId) {
			this.inFlightRequests = this.inFlightRequests.filter((prefetching) => {
				return prefetching.params.id !== visitId;
			});
		}
		extractStaleValues(cacheFor) {
			const [stale, expires] = this.cacheForToStaleAndExpires(cacheFor);
			return [timeToMs(stale), timeToMs(expires)];
		}
		cacheForToStaleAndExpires(cacheFor) {
			if (!Array.isArray(cacheFor)) return [cacheFor, cacheFor];
			switch (cacheFor.length) {
				case 0: return [0, 0];
				case 1: return [cacheFor[0], cacheFor[0]];
				default: return [cacheFor[0], cacheFor[1]];
			}
		}
		clearTimer(params) {
			const timer = this.removalTimers.find((removalTimer) => {
				return this.paramsAreEqual(removalTimer.params, params);
			});
			if (timer) {
				clearTimeout(timer.timer);
				this.removalTimers = this.removalTimers.filter((removalTimer) => removalTimer !== timer);
			}
		}
		scheduleForRemoval(params, expiresIn) {
			if (typeof window === "undefined") return;
			this.clearTimer(params);
			if (expiresIn > 0) {
				const timer = window.setTimeout(() => this.remove(params), expiresIn);
				this.removalTimers.push({
					params,
					timer
				});
			}
		}
		get(params) {
			return this.findCached(params) || this.findInFlight(params);
		}
		use(prefetched, params) {
			const id = `${params.url.pathname}-${Date.now()}-${Math.random().toString(36).substring(7)}`;
			const consumedParams = {
				...params,
				cached: true
			};
			this.currentUse = {
				id,
				async: params.async,
				params: consumedParams,
				response: null
			};
			trackPropRefresh(consumedParams);
			return prefetched.response.then((response) => {
				if (this.currentUse?.id !== id) return;
				response.mergeParams({
					...consumedParams,
					onPrefetched: () => {}
				});
				this.removeSingleUseItems(params);
				this.currentUse.response = response;
				return response.handle().finally(() => {
					if (this.currentUse?.id === id) this.currentUse = null;
				});
			}, (error) => {
				if (!(error instanceof HttpCancelledError)) throw error;
				if (this.currentUse?.id === id) this.currentUse = null;
				this.cancelUse(consumedParams);
			}).finally(() => untrackPropRefresh(consumedParams));
		}
		/**
		* A cached response isn't part of a request stream, so the router interrupts it here, like an in-flight
		* request of the stream its visit belongs to. One that's still waiting for its prefetch is cancelled.
		*/
		interruptInFlight({ async }) {
			const use = this.currentUse;
			if (use?.async !== async) return;
			this.currentUse = null;
			if (use.response) use.response.interrupt();
			else this.cancelUse(use.params);
		}
		/**
		* Both the router and a cancelled prefetch can cancel a visit that's waiting for it, but it only finishes once.
		*/
		cancelUse(params) {
			if (params.cancelled) return;
			params.cancelled = true;
			untrackPropRefresh(params);
			params.onCancel();
			params.onFinish(params);
		}
		removeSingleUseItems(params) {
			this.cached = this.cached.filter((prefetched) => {
				if (!this.paramsAreEqual(prefetched.params, params)) return true;
				return !prefetched.singleUse;
			});
		}
		findCached(params) {
			return this.cached.find((prefetched) => {
				return this.paramsAreEqual(prefetched.params, params);
			}) || null;
		}
		findInFlight(params) {
			return this.inFlightRequests.find((prefetched) => {
				return this.paramsAreEqual(prefetched.params, params);
			}) || null;
		}
		withoutPurposePrefetchHeader(params) {
			const newParams = cloneDeep$1(params);
			if (newParams.headers["Purpose"] === "prefetch") delete newParams.headers["Purpose"];
			return newParams;
		}
		paramsAreEqual(params1, params2) {
			return objectsAreEqual(this.withoutPurposePrefetchHeader(params1), this.withoutPurposePrefetchHeader(params2), [
				"id",
				"showProgress",
				"replace",
				"prefetch",
				"preserveScroll",
				"preserveState",
				"onBefore",
				"onBeforeUpdate",
				"onStart",
				"onProgress",
				"onFinish",
				"onCancel",
				"onSuccess",
				"onError",
				"onHttpException",
				"onNetworkError",
				"onFlash",
				"onPrefetched",
				"onCancelToken",
				"onPrefetching",
				"async",
				"viewTransition",
				"optimistic",
				"component",
				"pageProps",
				"cached"
			]);
		}
		updateCachedOncePropsFromCurrentPage() {
			this.cached.forEach((prefetched) => {
				prefetched.response.then((response) => {
					const pageResponse = response.getPageResponse();
					page$1.mergeOncePropsIntoResponse(pageResponse, { force: true });
					for (const [group, deferredProps] of Object.entries(pageResponse.deferredProps ?? {})) {
						const remaining = deferredProps.filter((prop) => get(pageResponse.props, prop) === void 0);
						if (remaining.length > 0) pageResponse.deferredProps[group] = remaining;
						else delete pageResponse.deferredProps[group];
					}
					const oncePropExpiresIn = this.getShortestOncePropTtl(pageResponse);
					if (oncePropExpiresIn === null) return;
					const prefetchExpiresIn = prefetched.expiresAt - Date.now();
					const expiresIn = Math.min(prefetchExpiresIn, oncePropExpiresIn);
					if (expiresIn > 0) this.scheduleForRemoval(prefetched.params, expiresIn);
					else this.remove(prefetched.params);
				});
			});
		}
		getShortestOncePropTtl(page2) {
			const expiryTimestamps = Object.values(page2.onceProps ?? {}).map((onceProp) => onceProp.expiresAt).filter((expiresAt) => !!expiresAt);
			if (expiryTimestamps.length === 0) return null;
			return Math.min(...expiryTimestamps) - Date.now();
		}
	};
	var prefetchedRequests = new PrefetchedRequests();
	var requestAnimationFrame$1 = (cb, times = 1) => {
		window.requestAnimationFrame(() => {
			if (times > 1) requestAnimationFrame$1(cb, times - 1);
			else cb();
		});
	};
	var getInitialPageFromDOM = (id) => {
		if (typeof window === "undefined") return null;
		const scriptEl = document.querySelector(`script[data-page="${id}"][type="application/json"]`);
		if (scriptEl?.textContent) return parsePage(scriptEl.textContent);
		return null;
	};
	var isServer = typeof window === "undefined";
	var isFirefox = !isServer && /Firefox/i.test(window.navigator.userAgent);
	var Scroll = class {
		static save() {
			history.saveScrollPositions(this.getScrollRegions());
		}
		static getScrollRegions() {
			return Array.from(this.regions()).map((region) => ({
				top: region.scrollTop,
				left: region.scrollLeft
			}));
		}
		static regions() {
			return document.querySelectorAll("[scroll-region]");
		}
		static scrollToTop() {
			if (isFirefox && getComputedStyle(document.documentElement).scrollBehavior === "smooth") return requestAnimationFrame$1(() => window.scrollTo(0, 0), 2);
			window.scrollTo(0, 0);
		}
		static reset() {
			if (!(isServer ? null : window.location.hash)) this.scrollToTop();
			this.regions().forEach((region) => {
				if (typeof region.scrollTo === "function") region.scrollTo(0, 0);
				else {
					region.scrollTop = 0;
					region.scrollLeft = 0;
				}
			});
			this.save();
			this.scrollToAnchor();
		}
		static scrollToAnchor() {
			const anchorHash = isServer ? null : window.location.hash;
			if (anchorHash) setTimeout(() => {
				const anchorElement = document.getElementById(anchorHash.slice(1));
				anchorElement ? anchorElement.scrollIntoView() : this.scrollToTop();
			});
		}
		static restore(scrollRegions) {
			if (isServer) return;
			window.requestAnimationFrame(() => {
				this.restoreDocument();
				this.restoreScrollRegions(scrollRegions);
			});
		}
		static restoreScrollRegions(scrollRegions) {
			if (isServer) return;
			this.regions().forEach((region, index) => {
				const scrollPosition = scrollRegions[index];
				if (!scrollPosition) return;
				if (typeof region.scrollTo === "function") region.scrollTo(scrollPosition.left, scrollPosition.top);
				else {
					region.scrollTop = scrollPosition.top;
					region.scrollLeft = scrollPosition.left;
				}
			});
		}
		static restoreDocument() {
			const scrollPosition = history.getDocumentScrollPosition();
			window.scrollTo(scrollPosition.left, scrollPosition.top);
		}
		static onScroll(event) {
			const target = event.target;
			if (typeof target.hasAttribute === "function" && target.hasAttribute("scroll-region")) this.save();
		}
		static onWindowScroll() {
			history.saveDocumentScrollPosition({
				top: window.scrollY,
				left: window.scrollX
			});
		}
	};
	var CurrentPage = class {
		page;
		swapComponent;
		resolveComponent;
		onFlashCallback;
		componentId = {};
		listeners = [];
		isFirstPageLoad = true;
		cleared = false;
		pendingDeferredProps = null;
		historyQuotaExceeded = false;
		optimisticBaseline = {};
		pendingOptimistics = [];
		optimisticCounter = 0;
		confirmedOptimisticId = 0;
		init({ initialPage, swapComponent, resolveComponent, onFlash }) {
			this.assignPage({
				...initialPage,
				flash: initialPage.flash ?? {},
				rescuedProps: initialPage.rescuedProps ?? []
			}, initialPage.deferredProps);
			this.swapComponent = swapComponent;
			this.resolveComponent = resolveComponent;
			this.onFlashCallback = onFlash;
			eventHandler.on("historyQuotaExceeded", () => {
				this.historyQuotaExceeded = true;
			});
			return this;
		}
		set(page2, { replace = false, preserveScroll = false, preserveState = false, viewTransition = false, cached = false, initialRender = false, clientSide = false, visitId, isCancelled = () => false, onCommit = () => {} } = {}) {
			const previousPendingDeferredProps = this.pendingDeferredProps;
			if (!(clientSide && this.isTheSame(page2) && page2.url === this.page.url) && Object.keys(page2.deferredProps || {}).length) {
				this.pendingDeferredProps = {
					deferredProps: page2.deferredProps,
					component: page2.component,
					url: page2.url
				};
				if (page2.initialDeferredProps === void 0) page2.initialDeferredProps = page2.deferredProps;
			}
			const pendingDeferredProps2 = this.pendingDeferredProps;
			this.componentId = {};
			const componentId = this.componentId;
			if (page2.clearHistory) {
				history.clear();
				prefetchedRequests.removeAll();
			}
			return this.resolve(page2.component, page2).then((component) => {
				if (componentId !== this.componentId || isCancelled()) {
					if (isCancelled() && this.pendingDeferredProps === pendingDeferredProps2) this.pendingDeferredProps = previousPendingDeferredProps;
					return;
				}
				onCommit();
				page2.rememberedState ??= {};
				const isServer3 = typeof window === "undefined";
				const location = !isServer3 ? window.location : new URL(page2.url);
				const scrollRegions = !isServer3 && preserveScroll ? Scroll.getScrollRegions() : [];
				replace = replace || isSameUrlWithoutHash(hrefToUrl(page2.url), location);
				const pageForHistory = {
					...page2,
					flash: {}
				};
				history.clearInitialState(history.rememberedState);
				return new Promise((resolve) => replace ? history.replaceState(pageForHistory, resolve) : history.pushState(pageForHistory, resolve)).then(() => {
					const isNewComponent = !this.isTheSame(page2);
					if (!isNewComponent && Object.keys(page2.props.errors || {}).length > 0) viewTransition = false;
					this.cleared = false;
					this.assignPage(page2, this.pendingDeferredPropsFor(page2));
					if (this.hasOnceProps()) prefetchedRequests.updateCachedOncePropsFromCurrentPage();
					if (isNewComponent) this.fireEventsFor("newComponent");
					if (this.isFirstPageLoad) this.fireEventsFor("firstLoad");
					this.isFirstPageLoad = false;
					if (this.historyQuotaExceeded) {
						this.historyQuotaExceeded = false;
						return;
					}
					return this.swap({
						component,
						page: page2,
						preserveState,
						viewTransition,
						initialRender
					}).then(() => {
						if (preserveScroll) window.requestAnimationFrame(() => Scroll.restoreScrollRegions(scrollRegions));
						else Scroll.reset();
						const deferredProps = this.pendingDeferredPropsFor(page2);
						if (deferredProps) eventHandler.fireInternalEvent("loadDeferredProps", deferredProps);
						this.pendingDeferredProps = null;
						if (!replace) fireNavigateEvent(page2, {
							type: "visit",
							cached,
							visitId
						});
					});
				});
			});
		}
		setQuietly(page2, { preserveState = false } = {}) {
			this.componentId = {};
			return this.resolve(page2.component, page2).then((component) => {
				this.cleared = false;
				this.assignPage(page2);
				history.setCurrent(page2);
				return this.swap({
					component,
					page: page2,
					preserveState,
					viewTransition: false
				});
			});
		}
		clear() {
			this.cleared = true;
		}
		isCleared() {
			return this.cleared;
		}
		get() {
			return this.page;
		}
		getWithoutFlashData() {
			return {
				...this.page,
				flash: {}
			};
		}
		hasOnceProps() {
			return Object.keys(this.page.onceProps ?? {}).length > 0;
		}
		/**
		* Replace the whole page object and announce it. The partial mutations below
		* deliberately do not, except `merge()`, which takes a `Partial<Page>` and is
		* handed a whole page by `history.replaceState`.
		*/
		assignPage(page2, pendingDeferredProps2) {
			this.page = page2;
			setPendingDeferredProps(page2.props, pendingDeferredProps2);
			eventHandler.fireInternalEvent("pageUpdated", page2);
		}
		pendingDeferredPropsFor(page2) {
			const pending = this.pendingDeferredProps;
			if (!pending || pending.component !== page2.component || pending.url !== page2.url) return;
			return pending.deferredProps;
		}
		merge(data) {
			this.page = {
				...this.page,
				...data
			};
		}
		setPropsQuietly(props) {
			this.page = {
				...this.page,
				props
			};
			return this.resolve(this.page.component, this.page).then((component) => {
				return this.swap({
					component,
					page: this.page,
					preserveState: true,
					viewTransition: false
				});
			});
		}
		setFlash(flash) {
			this.page = {
				...this.page,
				flash
			};
			this.onFlashCallback?.(flash);
		}
		setUrlHash(hash) {
			if (!this.page.url.includes(hash)) this.page.url += hash;
		}
		remember(data) {
			this.page.rememberedState = data;
		}
		swap({ component, page: page2, preserveState, viewTransition, initialRender = false }) {
			const doSwap = () => this.swapComponent({
				component,
				page: page2,
				preserveState,
				initialRender
			});
			if (!viewTransition || !document?.startViewTransition || document.visibilityState === "hidden") return doSwap();
			const viewTransitionCallback = typeof viewTransition === "boolean" ? () => null : viewTransition;
			const ignoreSkippedTransition = (promise) => {
				promise.catch((error) => {
					if (!(error instanceof DOMException)) throw error;
				});
			};
			return new Promise((resolve) => {
				const transitionResult = document.startViewTransition(() => doSwap().then(resolve));
				ignoreSkippedTransition(transitionResult.ready);
				ignoreSkippedTransition(transitionResult.finished);
				ignoreSkippedTransition(transitionResult.updateCallbackDone);
				viewTransitionCallback(transitionResult);
			});
		}
		resolve(component, page2) {
			return Promise.resolve(this.resolveComponent(component, page2));
		}
		nextOptimisticId() {
			return ++this.optimisticCounter;
		}
		markOptimisticConfirmed(id) {
			this.confirmedOptimisticId = Math.max(this.confirmedOptimisticId, id);
		}
		hasConfirmedOptimisticAfter(id) {
			return this.confirmedOptimisticId > id;
		}
		setBaseline(key, value) {
			if (!(key in this.optimisticBaseline)) this.optimisticBaseline[key] = value;
		}
		updateBaseline(key, value) {
			if (key in this.optimisticBaseline) this.optimisticBaseline[key] = value;
		}
		hasBaseline(key) {
			return key in this.optimisticBaseline;
		}
		registerOptimistic(id, callback) {
			this.pendingOptimistics.push({
				id,
				callback
			});
		}
		unregisterOptimistic(id) {
			this.pendingOptimistics = this.pendingOptimistics.filter((entry) => entry.id !== id);
		}
		replayOptimistics() {
			const baselineKeys = Object.keys(this.optimisticBaseline);
			if (baselineKeys.length === 0) return {};
			const props = cloneDeep$1(this.page.props);
			for (const key of baselineKeys) props[key] = cloneDeep$1(this.optimisticBaseline[key]);
			for (const { callback } of this.pendingOptimistics) {
				const result = callback(cloneDeep$1(props));
				if (result) Object.assign(props, result);
			}
			const replayedProps = {};
			for (const key of baselineKeys) replayedProps[key] = props[key];
			return replayedProps;
		}
		pendingOptimisticCount() {
			return this.pendingOptimistics.length;
		}
		clearOptimisticState() {
			this.optimisticBaseline = {};
			this.pendingOptimistics = [];
			this.confirmedOptimisticId = 0;
		}
		isTheSame(page2) {
			return this.page.component === page2.component;
		}
		on(event, callback) {
			this.listeners.push({
				event,
				callback
			});
			return () => {
				this.listeners = this.listeners.filter((listener) => listener.event !== event && listener.callback !== callback);
			};
		}
		fireEventsFor(event) {
			this.listeners.filter((listener) => listener.event === event).forEach((listener) => listener.callback());
		}
		mergeOncePropsIntoResponse(response, { force = false } = {}) {
			Object.entries(response.onceProps ?? {}).forEach(([key, onceProp]) => {
				const existingOnceProp = this.page.onceProps?.[key];
				if (existingOnceProp === void 0) return;
				if (force || get(response.props, onceProp.prop) === void 0) {
					set(response.props, onceProp.prop, get(this.page.props, existingOnceProp.prop));
					response.onceProps[key].expiresAt = existingOnceProp.expiresAt;
				}
			});
		}
	};
	var page$1 = new CurrentPage();
	var Queue = class {
		items = [];
		processingPromise = null;
		add(item) {
			this.items.push(item);
			return this.process();
		}
		process() {
			this.processingPromise ??= this.processNext().then(() => {
				this.processingPromise = null;
				if (this.items.length > 0) return this.process();
			}, (error) => {
				this.processingPromise = null;
				throw error;
			});
			return this.processingPromise;
		}
		processNext() {
			const next = this.items.shift();
			if (next) return Promise.resolve(next()).then(() => this.processNext());
			return Promise.resolve();
		}
	};
	var isServer2 = typeof window === "undefined";
	var queue = new Queue();
	var isChromeIOS = !isServer2 && /CriOS/.test(window.navigator.userAgent);
	var History = class {
		rememberedState = "rememberedState";
		scrollRegions = "scrollRegions";
		preserveUrl = false;
		current = {};
		initialState = null;
		remember(data, key) {
			this.replaceState({
				...page$1.getWithoutFlashData(),
				rememberedState: {
					...page$1.get()?.rememberedState ?? {},
					[key]: data
				}
			});
		}
		restore(key) {
			if (!isServer2) return this.current[this.rememberedState]?.[key] !== void 0 ? this.current[this.rememberedState]?.[key] : this.initialState?.[this.rememberedState]?.[key];
		}
		pushState(page2, cb = null) {
			if (isServer2) return;
			if (this.preserveUrl) {
				cb && cb();
				return;
			}
			this.current = page2;
			queue.add(() => {
				return this.getPageData(page2).then((data) => {
					const doPush = () => this.doPushState({ page: data }, page2.url).then(() => cb?.());
					if (isChromeIOS) return new Promise((resolve) => {
						setTimeout(() => doPush().then(resolve));
					});
					return doPush();
				});
			});
		}
		clonePageProps(page2) {
			try {
				structuredClone(page2.props);
				return page2;
			} catch {
				return {
					...page2,
					props: cloneDeep$1(page2.props)
				};
			}
		}
		getPageData(page2) {
			const pageWithClonedProps = this.clonePageProps(page2);
			return new Promise((resolve) => {
				return page2.encryptHistory ? encryptHistory(pageWithClonedProps).then(resolve) : resolve(pageWithClonedProps);
			});
		}
		processQueue() {
			return queue.process();
		}
		decrypt(page2 = null) {
			if (isServer2) return Promise.resolve(page2 ?? page$1.get());
			const pageData = page2 ?? window.history.state?.page;
			return this.decryptPageData(pageData).then((data) => {
				if (!data) throw new Error("Unable to decrypt history");
				if (this.initialState === null) this.initialState = data ?? void 0;
				else this.current = data ?? {};
				return data;
			});
		}
		decryptPageData(pageData) {
			return pageData instanceof ArrayBuffer ? decryptHistory(pageData) : Promise.resolve(pageData);
		}
		saveScrollPositions(scrollRegions) {
			queue.add(() => {
				return Promise.resolve().then(() => {
					if (!window.history.state?.page) return;
					if (isEqual(this.getScrollRegions(), scrollRegions)) return;
					return this.doReplaceState({
						page: window.history.state.page,
						scrollRegions
					});
				});
			});
		}
		saveDocumentScrollPosition(scrollRegion) {
			queue.add(() => {
				return Promise.resolve().then(() => {
					if (!window.history.state?.page) return;
					if (isEqual(this.getDocumentScrollPosition(), scrollRegion)) return;
					return this.doReplaceState({
						page: window.history.state.page,
						documentScrollPosition: scrollRegion
					});
				});
			});
		}
		getScrollRegions() {
			return window.history.state?.scrollRegions || [];
		}
		getDocumentScrollPosition() {
			return window.history.state?.documentScrollPosition || {
				top: 0,
				left: 0
			};
		}
		replaceState(page2, cb = null) {
			if (isEqual(this.current, page2)) {
				cb && cb();
				return;
			}
			const { flash, ...pageWithoutFlash } = page2;
			page$1.merge(pageWithoutFlash);
			if (isServer2) return;
			if (this.preserveUrl) {
				cb && cb();
				return;
			}
			this.current = page2;
			queue.add(() => {
				return this.getPageData(page2).then((data) => {
					const doReplace = () => this.doReplaceState({ page: data }, page2.url).then(() => cb?.());
					if (isChromeIOS) return new Promise((resolve) => {
						setTimeout(() => doReplace().then(resolve));
					});
					return doReplace();
				});
			});
		}
		isHistoryThrottleError(error) {
			return error instanceof Error && error.name === "SecurityError" && (error.message.includes("history.pushState") || error.message.includes("history.replaceState"));
		}
		isQuotaExceededError(error) {
			return error instanceof Error && error.name === "QuotaExceededError";
		}
		withThrottleProtection(cb) {
			return Promise.resolve().then(() => {
				try {
					return cb();
				} catch (error) {
					if (!this.isHistoryThrottleError(error)) throw error;
					console.error(error.message);
				}
			});
		}
		doReplaceState(data, url) {
			return this.withThrottleProtection(() => {
				try {
					window.history.replaceState({
						...data,
						scrollRegions: data.scrollRegions ?? window.history.state?.scrollRegions,
						documentScrollPosition: data.documentScrollPosition ?? window.history.state?.documentScrollPosition
					}, "", url);
				} catch (error) {
					if (!this.isQuotaExceededError(error)) throw error;
					console.error(error.message);
				}
			});
		}
		doPushState(data, url) {
			return this.withThrottleProtection(() => {
				try {
					window.history.pushState(data, "", url);
				} catch (error) {
					if (!this.isQuotaExceededError(error)) throw error;
					eventHandler.fireInternalEvent("historyQuotaExceeded", url);
				}
			});
		}
		getState(key, defaultValue) {
			return this.current?.[key] ?? defaultValue;
		}
		deleteState(key) {
			if (this.current[key] !== void 0) {
				delete this.current[key];
				this.replaceState(this.current);
			}
		}
		clearInitialState(key) {
			if (this.initialState && this.initialState[key] !== void 0) this.initialState = {
				...this.initialState,
				[key]: void 0
			};
		}
		browserHasHistoryEntry() {
			return !isServer2 && !!window.history.state?.page;
		}
		clear() {
			SessionStorage.remove(historySessionStorageKeys.key);
			SessionStorage.remove(historySessionStorageKeys.iv);
		}
		setCurrent(page2) {
			this.current = page2;
		}
		isValidState(state) {
			return !!state.page;
		}
		getAllState() {
			return this.current;
		}
	};
	if (typeof window !== "undefined" && window.history.scrollRestoration) window.history.scrollRestoration = "manual";
	var history = new History();
	var EventHandler = class {
		internalListeners = [];
		onWindowScroll = debounce(() => Scroll.onWindowScroll(), 100);
		onScroll = debounce((event) => Scroll.onScroll(event), 100);
		init() {
			if (typeof window !== "undefined") {
				window.addEventListener("popstate", this.handlePopstateEvent.bind(this));
				window.addEventListener("pageshow", this.handlePageshowEvent.bind(this));
				window.addEventListener("scroll", this.onWindowScroll, true);
			}
			if (typeof document !== "undefined") document.addEventListener("scroll", this.onScroll, true);
		}
		onGlobalEvent(type, callback) {
			const listener = ((event) => {
				const response = callback(event);
				if (event.cancelable && !event.defaultPrevented && response === false) event.preventDefault();
			});
			return this.registerListener(`inertia:${type}`, listener);
		}
		on(event, callback) {
			this.internalListeners.push({
				event,
				listener: callback
			});
			return () => {
				this.internalListeners = this.internalListeners.filter((listener) => listener.listener !== callback);
			};
		}
		onMissingHistoryItem() {
			page$1.clear();
			this.fireInternalEvent("missingHistoryItem");
		}
		fireInternalEvent(event, ...args) {
			this.internalListeners.filter((listener) => listener.event === event).forEach((listener) => listener.listener(...args));
		}
		registerListener(type, listener) {
			document.addEventListener(type, listener);
			return () => document.removeEventListener(type, listener);
		}
		handlePageshowEvent(event) {
			if (event.persisted) history.decrypt().catch(() => this.onMissingHistoryItem());
		}
		handlePopstateEvent(event) {
			this.onWindowScroll.cancel();
			this.onScroll.cancel();
			const state = event.state || null;
			if (state === null) {
				const url = hrefToUrl(page$1.get().url);
				url.hash = window.location.hash;
				history.replaceState({
					...page$1.getWithoutFlashData(),
					url: url.href
				});
				Scroll.reset();
				return;
			}
			if (!history.isValidState(state)) return this.onMissingHistoryItem();
			router.cancelAll({ prefetch: false });
			history.decrypt(state.page).then((data) => {
				if (page$1.get().version !== data.version) {
					this.onMissingHistoryItem();
					return;
				}
				page$1.setQuietly(data, { preserveState: false }).then(() => {
					Scroll.restore(history.getScrollRegions());
					fireNavigateEvent(page$1.get(), { type: "history" });
					const pendingDeferred = {};
					const pageProps = page$1.get().props;
					for (const [group, props] of Object.entries(data.initialDeferredProps ?? data.deferredProps ?? {})) {
						const missing = props.filter((prop) => get(pageProps, prop) === void 0);
						if (missing.length > 0) pendingDeferred[group] = missing;
					}
					if (Object.keys(pendingDeferred).length > 0) this.fireInternalEvent("loadDeferredProps", pendingDeferred);
				});
			}).catch(() => {
				this.onMissingHistoryItem();
			});
		}
	};
	var eventHandler = new EventHandler();
	var NavigationType = class {
		type;
		constructor() {
			this.type = this.resolveType();
		}
		resolveType() {
			if (typeof window === "undefined") return "navigate";
			return (window.performance?.getEntriesByType("navigation")[0])?.type ?? "navigate";
		}
		get() {
			return this.type;
		}
		isBackForward() {
			return this.type === "back_forward";
		}
		isReload() {
			return this.type === "reload";
		}
	};
	var navigationType = new NavigationType();
	function uid() {
		const cryptoObj = typeof window !== "undefined" ? window.crypto : void 0;
		if (cryptoObj?.randomUUID) return cryptoObj.randomUUID();
		const randomByte = () => cryptoObj?.getRandomValues ? cryptoObj.getRandomValues(/* @__PURE__ */ new Uint8Array(1))[0] : Math.floor(Math.random() * 256);
		return "10000000-1000-4000-8000-100000000000".replace(/[018]/g, (c) => (+c ^ randomByte() & 15 >> +c / 4).toString(16));
	}
	var InitialVisit = class {
		static handle() {
			this.clearRememberedStateOnReload();
			[
				this.handleBackForward,
				this.handleLocation,
				this.handleDefault
			].find((handler) => handler.bind(this)());
		}
		static clearRememberedStateOnReload() {
			if (navigationType.isReload()) {
				history.deleteState(history.rememberedState);
				history.clearInitialState(history.rememberedState);
			}
		}
		static handleBackForward() {
			if (!navigationType.isBackForward() || !history.browserHasHistoryEntry()) return false;
			const scrollRegions = history.getScrollRegions();
			history.decrypt().then((data) => {
				if (page$1.get().version !== data.version) {
					this.handleDefault();
					return;
				}
				const visitId = uid();
				page$1.set(data, {
					preserveScroll: true,
					preserveState: true,
					visitId
				}).then(() => {
					Scroll.restore(scrollRegions);
					fireNavigateEvent(page$1.get(), {
						type: "history",
						visitId
					});
				});
			}).catch(() => {
				eventHandler.onMissingHistoryItem();
			});
			return true;
		}
		/**
		* @link https://inertiajs.com/redirects#external-redirects
		*/
		static handleLocation() {
			if (!SessionStorage.exists(SessionStorage.locationVisitKey)) return false;
			const locationVisit = SessionStorage.get(SessionStorage.locationVisitKey) || {};
			SessionStorage.remove(SessionStorage.locationVisitKey);
			if (typeof window !== "undefined") page$1.setUrlHash(window.location.hash);
			history.decrypt(page$1.get()).then(() => {
				const visitId = uid();
				const rememberedState = history.getState(history.rememberedState, {});
				const scrollRegions = history.getScrollRegions();
				page$1.remember(rememberedState);
				page$1.set(page$1.get(), {
					preserveScroll: locationVisit.preserveScroll,
					preserveState: true,
					initialRender: true,
					visitId
				}).then(() => {
					if (locationVisit.preserveScroll) Scroll.restore(scrollRegions);
					this.fireInitialEvents(visitId);
				});
			}).catch(() => {
				eventHandler.onMissingHistoryItem();
			});
			return true;
		}
		static handleDefault() {
			if (typeof window !== "undefined") page$1.setUrlHash(window.location.hash);
			const visitId = uid();
			page$1.set(page$1.get(), {
				preserveScroll: true,
				preserveState: true,
				initialRender: true,
				visitId
			}).then(() => {
				if (navigationType.isReload()) Scroll.restore(history.getScrollRegions());
				else Scroll.scrollToAnchor();
				this.fireInitialEvents(visitId);
			});
		}
		static fireInitialEvents(visitId) {
			const page2 = page$1.get();
			fireNavigateEvent(page2, {
				type: "initial",
				visitId
			});
			if (Object.keys(page2.flash).length > 0) queueMicrotask(() => fireFlashEvent(page2.flash));
		}
	};
	var Poll = class {
		intervalId = null;
		timeoutId = null;
		hidden = false;
		background;
		cb;
		interval;
		cbCount = 0;
		mode;
		inFlight = false;
		currentCancel = null;
		stopped = true;
		instanceId = 0;
		lastPolledAt = 0;
		constructor(interval, cb, options) {
			this.background = options.background ?? (options.keepAlive ? "continue" : "throttle");
			this.hidden = typeof document !== "undefined" && document.hidden;
			this.mode = options.mode ?? "overlap";
			this.cb = cb;
			this.interval = interval;
			if (options.autoStart ?? true) this.start();
		}
		stop() {
			this.stopped = true;
			this.instanceId++;
			this.inFlight = false;
			this.currentCancel = null;
			this.clearTimers();
		}
		start() {
			if (typeof window === "undefined") return;
			this.stop();
			this.stopped = false;
			this.lastPolledAt = Date.now();
			if (this.isPaused()) return;
			if (this.mode === "rest") {
				this.scheduleNext();
				return;
			}
			this.startInterval();
		}
		isInBackground(hidden2) {
			if (hidden2 === this.hidden) return;
			this.hidden = hidden2;
			if (this.isThrottled()) this.cbCount = 0;
			if (this.background !== "pause") return;
			if (hidden2) this.clearTimers();
			else this.resume();
		}
		isThrottled() {
			return this.hidden && this.background === "throttle";
		}
		isPaused() {
			return this.hidden && this.background === "pause";
		}
		resume() {
			if (this.stopped || this.mode === "rest" && this.inFlight) return;
			const remaining = this.interval - (Date.now() - this.lastPolledAt);
			if (remaining > 0) {
				this.timeoutId = window.setTimeout(() => {
					this.timeoutId = null;
					this.resume();
				}, remaining);
				return;
			}
			this.fire();
			if (this.mode !== "rest") this.startInterval();
		}
		startInterval() {
			this.intervalId = window.setInterval(() => this.tick(), this.interval);
		}
		clearTimers() {
			if (this.intervalId) {
				clearInterval(this.intervalId);
				this.intervalId = null;
			}
			if (this.timeoutId) {
				clearTimeout(this.timeoutId);
				this.timeoutId = null;
			}
		}
		scheduleNext() {
			if (this.stopped || this.isPaused()) return;
			this.timeoutId = window.setTimeout(() => {
				this.timeoutId = null;
				this.tick();
			}, this.interval);
		}
		tick() {
			const throttled = this.isThrottled();
			if (!throttled || this.cbCount % 10 === 0) this.fire();
			else if (this.mode === "rest") this.scheduleNext();
			if (throttled) this.cbCount++;
		}
		fire() {
			if (this.inFlight && this.mode === "cancel") this.currentCancel?.();
			this.lastPolledAt = Date.now();
			const instance = this.instanceId;
			this.cb({
				onStart: (cancel) => {
					if (instance !== this.instanceId) return;
					this.inFlight = true;
					this.currentCancel = cancel;
				},
				onFinish: () => {
					if (instance !== this.instanceId) return;
					this.inFlight = false;
					this.currentCancel = null;
					if (this.mode === "rest") {
						this.lastPolledAt = Date.now();
						this.scheduleNext();
					}
				}
			});
		}
	};
	var listeners2 = /* @__PURE__ */ new Set();
	var registered = false;
	var register = () => {
		if (registered || typeof document === "undefined") return;
		registered = true;
		document.addEventListener("visibilitychange", () => {
			listeners2.forEach((listener) => listener(document.hidden));
		}, false);
	};
	var visibility = {
		isHidden() {
			return typeof document !== "undefined" && document.hidden;
		},
		onChange(listener) {
			register();
			listeners2.add(listener);
			return () => {
				listeners2.delete(listener);
			};
		}
	};
	var Polls = class {
		polls = [];
		constructor() {
			this.setupVisibilityListener();
		}
		get count() {
			return this.polls.length;
		}
		add(interval, cb, options) {
			const poll = new Poll(interval, cb, options);
			poll.isInBackground(visibility.isHidden());
			this.polls.push(poll);
			return {
				stop: () => poll.stop(),
				start: () => poll.start(),
				destroy: () => {
					poll.stop();
					this.polls = this.polls.filter((p) => p !== poll);
				}
			};
		}
		clear() {
			this.polls.forEach((poll) => poll.stop());
			this.polls = [];
		}
		setupVisibilityListener() {
			visibility.onChange((hidden2) => {
				this.polls.forEach((poll) => poll.isInBackground(hidden2));
			});
		}
	};
	var polls = new Polls();
	var HttpHandlers = class {
		requestHandlers = [];
		responseHandlers = [];
		errorHandlers = [];
		onRequest(handler) {
			this.requestHandlers.push(handler);
			return () => {
				this.requestHandlers = this.requestHandlers.filter((h) => h !== handler);
			};
		}
		onResponse(handler) {
			this.responseHandlers.push(handler);
			return () => {
				this.responseHandlers = this.responseHandlers.filter((h) => h !== handler);
			};
		}
		onError(handler) {
			this.errorHandlers.push(handler);
			return () => {
				this.errorHandlers = this.errorHandlers.filter((h) => h !== handler);
			};
		}
		async processRequest(config2) {
			let result = config2;
			for (const handler of this.requestHandlers) result = await handler(result);
			return result;
		}
		async processResponse(response) {
			let result = response;
			for (const handler of this.responseHandlers) result = await handler(result);
			return result;
		}
		async processError(error) {
			for (const handler of this.errorHandlers) await handler(error);
		}
	};
	var httpHandlers = new HttpHandlers();
	function getCookie(name) {
		const match = document.cookie.match(new RegExp("(^|;\\s*)(" + name + ")=([^;]*)"));
		return match ? decodeURIComponent(match[3]) : null;
	}
	function parseHeaders(xhr) {
		const headers = {};
		xhr.getAllResponseHeaders().split("\r\n").forEach((line) => {
			const index = line.indexOf(":");
			if (index > 0) headers[line.slice(0, index).toLowerCase().trim()] = line.slice(index + 1).trim();
		});
		return headers;
	}
	function isFormDataRequestBody(value) {
		return typeof FormData !== "undefined" && value instanceof FormData;
	}
	function isRawRequestBody(value) {
		return typeof value === "string" || isFormDataRequestBody(value) || typeof Blob !== "undefined" && value instanceof Blob || typeof ArrayBuffer !== "undefined" && value instanceof ArrayBuffer || typeof ArrayBuffer !== "undefined" && ArrayBuffer.isView(value) || typeof URLSearchParams !== "undefined" && value instanceof URLSearchParams;
	}
	function setHeaders(xhr, config2) {
		if (!config2.headers) return;
		const isFormData2 = isFormDataRequestBody(config2.data);
		Object.entries(config2.headers).forEach(([key, value]) => {
			if (key.toLowerCase() !== "content-type" || !isFormData2) xhr.setRequestHeader(key, String(value));
		});
	}
	function buildUrlWithParams(url, params) {
		if (!params || Object.keys(params).length === 0) return url;
		const [urlWithParams] = mergeDataIntoQueryString("get", url, params);
		return urlWithParams;
	}
	var XhrHttpClient = class {
		xsrfCookieName;
		xsrfHeaderName;
		constructor(options = {}) {
			this.xsrfCookieName = options.xsrfCookieName ?? "XSRF-TOKEN";
			this.xsrfHeaderName = options.xsrfHeaderName ?? "X-XSRF-TOKEN";
		}
		async request(config2) {
			const processedConfig = await httpHandlers.processRequest(config2);
			try {
				const response = await this.doRequest(processedConfig);
				return await httpHandlers.processResponse(response);
			} catch (error) {
				if (error instanceof HttpResponseError || error instanceof HttpNetworkError || error instanceof HttpCancelledError) await httpHandlers.processError(error);
				throw error;
			}
		}
		doRequest(config2) {
			return new Promise((resolve, reject) => {
				if (config2.signal?.aborted) {
					reject(new HttpCancelledError("Request was cancelled", config2.url));
					return;
				}
				const xhr = new XMLHttpRequest();
				const url = buildUrlWithParams(config2.url, config2.params);
				xhr.open(config2.method.toUpperCase(), url, true);
				const xsrfToken = isSameOrigin(url) ? getCookie(this.xsrfCookieName) : null;
				if (xsrfToken) xhr.setRequestHeader(this.xsrfHeaderName, xsrfToken);
				if (!Object.keys(config2.headers ?? {}).some((key) => key.toLowerCase() === "x-requested-with")) xhr.setRequestHeader("X-Requested-With", "XMLHttpRequest");
				let body = null;
				if (config2.data !== null && config2.data !== void 0) {
					if (isRawRequestBody(config2.data)) body = config2.data;
					else if (typeof config2.data === "object") {
						body = JSON.stringify(config2.data);
						if (!config2.headers?.["Content-Type"] && !config2.headers?.["content-type"]) xhr.setRequestHeader("Content-Type", "application/json");
					} else body = String(config2.data);
				}
				setHeaders(xhr, config2);
				if (config2.onUploadProgress) xhr.upload.onprogress = (event) => {
					const progress3 = event.lengthComputable ? event.loaded / event.total : void 0;
					config2.onUploadProgress({
						progress: progress3,
						percentage: progress3 ? Math.round(progress3 * 100) : 0,
						loaded: event.loaded,
						total: event.lengthComputable ? event.total : void 0
					});
				};
				if (config2.signal) config2.signal.addEventListener("abort", () => xhr.abort());
				xhr.onabort = () => reject(new HttpCancelledError("Request was cancelled", config2.url));
				xhr.onerror = () => reject(new HttpNetworkError("Network error", config2.url));
				xhr.onload = () => {
					const response = {
						status: xhr.status,
						data: xhr.responseText,
						headers: parseHeaders(xhr)
					};
					if (xhr.status >= 400) reject(new HttpResponseError(`Request failed with status ${xhr.status}`, response, config2.url));
					else resolve(response);
				};
				xhr.send(body);
			});
		}
	};
	var xhrHttpClient = new XhrHttpClient();
	client.withSerializer(stringifyJson);
	var httpClient = xhrHttpClient;
	function isHttpClientOptions(client) {
		return !("request" in client);
	}
	var http = {
		/**
		* Get the current HTTP client
		*/
		getClient() {
			return httpClient;
		},
		/**
		* Set the HTTP client to use for all Inertia requests
		*/
		setClient(clientOrOptions) {
			if (!isHttpClientOptions(clientOrOptions)) {
				httpClient = clientOrOptions;
				return;
			}
			httpClient = new XhrHttpClient(clientOrOptions);
			if (clientOrOptions.xsrfCookieName) client.withXsrfCookieName(clientOrOptions.xsrfCookieName);
			if (clientOrOptions.xsrfHeaderName) client.withXsrfHeaderName(clientOrOptions.xsrfHeaderName);
		},
		/**
		* Register a request handler that runs before each request
		*/
		onRequest: httpHandlers.onRequest.bind(httpHandlers),
		/**
		* Register a response handler that runs after each successful response
		*/
		onResponse: httpHandlers.onResponse.bind(httpHandlers),
		/**
		* Register an error handler that runs when a request fails
		*/
		onError: httpHandlers.onError.bind(httpHandlers),
		/**
		* Process a request config through all registered request handlers.
		* For use by custom HttpClient implementations.
		*/
		processRequest: httpHandlers.processRequest.bind(httpHandlers),
		/**
		* Process a response through all registered response handlers.
		* For use by custom HttpClient implementations.
		*/
		processResponse: httpHandlers.processResponse.bind(httpHandlers),
		/**
		* Process an error through all registered error handlers.
		* For use by custom HttpClient implementations.
		*/
		processError: httpHandlers.processError.bind(httpHandlers)
	};
	var VisitInterceptors = class {
		requestHandlers = [];
		responseHandlers = [];
		onVisitRequest(handler) {
			this.requestHandlers.push(handler);
			return () => {
				this.requestHandlers = this.requestHandlers.filter((h) => h !== handler);
			};
		}
		onVisitResponse(handler) {
			this.responseHandlers.push(handler);
			return () => {
				this.responseHandlers = this.responseHandlers.filter((h) => h !== handler);
			};
		}
		async processRequest(visit, config2) {
			let result = config2;
			for (const handler of this.requestHandlers) result = await handler(visit, result);
			return result;
		}
		async processResponse(visit, response) {
			let result = response;
			for (const handler of this.responseHandlers) result = await handler(visit, result);
			return result;
		}
	};
	var interceptors = new VisitInterceptors();
	function exposeInterceptors() {
		if (typeof window === "undefined") return;
		window.__inertia_interceptors__ = interceptors;
	}
	var RequestParams = class _RequestParams {
		callbacks = [];
		params;
		constructor(params) {
			if (!params.prefetch) this.params = params;
			else {
				const wrappedCallbacks = {
					onBefore: this.wrapCallback(params, "onBefore"),
					onBeforeUpdate: this.wrapCallback(params, "onBeforeUpdate"),
					onStart: this.wrapCallback(params, "onStart"),
					onProgress: this.wrapCallback(params, "onProgress"),
					onFinish: this.wrapCallback(params, "onFinish"),
					onCancel: this.wrapCallback(params, "onCancel"),
					onSuccess: this.wrapCallback(params, "onSuccess"),
					onError: this.wrapCallback(params, "onError"),
					onHttpException: this.wrapCallback(params, "onHttpException"),
					onNetworkError: this.wrapCallback(params, "onNetworkError"),
					onFlash: this.wrapCallback(params, "onFlash"),
					onCancelToken: this.wrapCallback(params, "onCancelToken"),
					onPrefetched: this.wrapCallback(params, "onPrefetched"),
					onPrefetching: this.wrapCallback(params, "onPrefetching")
				};
				this.params = {
					...params,
					...wrappedCallbacks,
					onPrefetchResponse: params.onPrefetchResponse || (() => {}),
					onPrefetchError: params.onPrefetchError || (() => {})
				};
			}
		}
		static create(params) {
			return new _RequestParams(params);
		}
		data() {
			return this.params.method === "get" ? null : this.params.data;
		}
		queryParams() {
			return this.params.method === "get" ? this.params.data : {};
		}
		isPartial() {
			return this.params.only.length > 0 || this.params.except.length > 0 || this.params.reset.length > 0;
		}
		isPrefetch() {
			return this.params.prefetch === true;
		}
		isDeferredPropsRequest() {
			return this.params.deferredProps === true;
		}
		isPollRequest() {
			return this.params.poll === true;
		}
		isQueryMethodReload() {
			return this.params.queryMethodReload === true;
		}
		onCancelToken(cb) {
			this.params.onCancelToken({ cancel: cb });
		}
		markAsFinished() {
			this.params.completed = true;
			this.params.cancelled = false;
			this.params.interrupted = false;
		}
		markAsCancelled({ cancelled = true, interrupted = false }) {
			this.params.onCancel();
			this.params.completed = false;
			this.params.cancelled = cancelled;
			this.params.interrupted = interrupted;
		}
		wasCancelledAtAll() {
			return this.params.cancelled || this.params.interrupted;
		}
		onFinish() {
			this.params.onFinish(this.params);
		}
		onStart() {
			this.params.onStart(this.params);
		}
		onPrefetching() {
			this.params.onPrefetching(this.params);
		}
		onPrefetchResponse(response) {
			if (this.params.onPrefetchResponse) this.params.onPrefetchResponse(response);
		}
		onPrefetchError(error) {
			if (this.params.onPrefetchError) this.params.onPrefetchError(error);
		}
		all() {
			return this.params;
		}
		headers() {
			const headers = { ...this.params.headers };
			if (this.isPartial()) headers["X-Inertia-Partial-Component"] = page$1.get().component;
			const only = this.params.only.concat(this.params.reset);
			if (only.length > 0) headers["X-Inertia-Partial-Data"] = only.join(",");
			if (this.params.except.length > 0) headers["X-Inertia-Partial-Except"] = this.params.except.join(",");
			if (this.params.reset.length > 0) headers["X-Inertia-Reset"] = this.params.reset.join(",");
			if (this.params.errorBag && this.params.errorBag.length > 0) headers["X-Inertia-Error-Bag"] = this.params.errorBag;
			return headers;
		}
		setPreserveOptions(page2) {
			this.params.preserveScroll = _RequestParams.resolvePreserveOption(this.params.preserveScroll, page2);
			this.params.preserveState = _RequestParams.resolvePreserveOption(this.params.preserveState, page2);
		}
		runCallbacks() {
			this.callbacks.forEach(({ name, args }) => {
				this.params[name](...args);
			});
		}
		merge(toMerge) {
			this.params = {
				...this.params,
				...toMerge
			};
		}
		wrapCallback(params, name) {
			return (...args) => {
				this.recordCallback(name, args);
				params[name](...args);
			};
		}
		recordCallback(name, args) {
			this.callbacks.push({
				name,
				args
			});
		}
		static resolvePreserveOption(value, page2) {
			if (typeof value === "function") return value(page2);
			if (value === "errors") return Object.keys(page2.props.errors || {}).length > 0;
			return value;
		}
		/**
		* Async visits run in the background, so only a sync visit to another URL leaves the page.
		* Partial visits update the page they're on, so for those only another path counts.
		* A full QUERY visit may carry a different body to the same URL, so it always leaves the page.
		*/
		leavesPage(pageUrl, destinationUrl) {
			if (this.params.async) return false;
			return this.isPartial() ? !isSameUrlWithoutQueryOrHash(destinationUrl, pageUrl) : this.params.method === "query" || !isSameUrlWithoutHash(destinationUrl, pageUrl);
		}
	};
	var dialog_default = {
		createIframeAndPage(html) {
			if (typeof html === "object") html = `All Inertia requests must receive a valid Inertia response, however a plain JSON response was received.<hr>${JSON.stringify(html)}`;
			const page2 = document.createElement("html");
			page2.innerHTML = html;
			page2.querySelectorAll("a").forEach((a) => a.setAttribute("target", "_top"));
			const iframe = document.createElement("iframe");
			iframe.style.backgroundColor = "white";
			iframe.style.borderRadius = "5px";
			iframe.style.width = "100%";
			iframe.style.height = "100%";
			iframe.setAttribute("sandbox", "allow-scripts");
			return {
				iframe,
				page: page2
			};
		},
		show(html) {
			const { iframe, page: page2 } = this.createIframeAndPage(html);
			iframe.style.boxSizing = "border-box";
			iframe.style.display = "block";
			const dialog = document.createElement("dialog");
			dialog.id = "inertia-error-dialog";
			Object.assign(dialog.style, {
				width: "calc(100vw - 100px)",
				height: "calc(100vh - 100px)",
				padding: "0",
				margin: "auto",
				border: "none",
				backgroundColor: "transparent"
			});
			const dialogStyleElement = document.createElement("style");
			dialogStyleElement.textContent = `
      dialog#inertia-error-dialog::backdrop {
        background-color: rgba(0, 0, 0, 0.6);
      }

      dialog#inertia-error-dialog:focus {
        outline: none;
      }
    `;
			const nonce = config$1.get("nonce");
			if (nonce) dialogStyleElement.nonce = nonce;
			document.head.appendChild(dialogStyleElement);
			dialog.addEventListener("click", (event) => {
				if (event.target === dialog) dialog.close();
			});
			dialog.addEventListener("close", () => {
				dialogStyleElement.remove();
				dialog.remove();
			});
			dialog.appendChild(iframe);
			document.body.prepend(dialog);
			dialog.showModal();
			dialog.focus();
			iframe.srcdoc = page2.outerHTML;
		}
	};
	var queue2 = new Queue();
	var Response = class _Response {
		constructor(requestParams, response, originatingPage, optimisticId = null) {
			this.requestParams = requestParams;
			this.response = response;
			this.originatingPage = originatingPage;
			this.optimisticId = optimisticId;
		}
		requestParams;
		response;
		originatingPage;
		optimisticId;
		wasPrefetched = false;
		processed = false;
		pageApplied = false;
		static create(params, response, originatingPage, optimisticId = null) {
			return new _Response(params, response, originatingPage, optimisticId);
		}
		isProcessed() {
			return this.processed;
		}
		async handlePrefetch() {
			const { method, url } = this.requestParams.all();
			if (method !== "query" && isSameUrlWithoutHash(url, window.location)) this.handle();
		}
		async handle() {
			return queue2.add(() => this.process());
		}
		async process() {
			this.pageApplied = false;
			if (this.requestParams.all().prefetch) {
				this.wasPrefetched = true;
				this.requestParams.all().prefetch = false;
				this.requestParams.all().onPrefetched(this.response, this.requestParams.all());
				firePrefetchedEvent(this.response, this.requestParams.all());
				return Promise.resolve();
			}
			this.requestParams.runCallbacks();
			this.processed = true;
			if (this.requestParams.wasCancelledAtAll()) return;
			if (!this.isInertiaResponse()) return this.handleNonInertiaResponse();
			if (this.isHttpException()) {
				const response = {
					...this.response,
					data: this.getDataFromResponse(this.response.data)
				};
				if (this.requestParams.all().onHttpException(response) === false) return;
				if (!fireHttpExceptionEvent(response)) return;
			}
			await history.processQueue();
			history.preserveUrl = this.requestParams.all().preserveUrl;
			try {
				await this.setPage();
				if (this.requestParams.wasCancelledAtAll() && !this.pageApplied) return;
				const { flash } = page$1.get();
				if (Object.keys(flash).length > 0 && !this.requestParams.isDeferredPropsRequest()) {
					fireFlashEvent(flash);
					this.requestParams.all().onFlash(flash);
				}
				const errors = page$1.get().props.errors || {};
				if (Object.keys(errors).length > 0) {
					const scopedErrors = this.getScopedErrors(errors);
					fireErrorEvent(scopedErrors, {
						page: page$1.get(),
						visitId: this.requestParams.all().id
					});
					return this.requestParams.all().onError(scopedErrors);
				}
				router.flushByCacheTags(this.requestParams.all().invalidateCacheTags || []);
				if (!this.wasPrefetched) router.flush(page$1.get().url);
				fireSuccessEvent(page$1.get(), { visitId: this.requestParams.all().id });
				await this.requestParams.all().onSuccess(page$1.get());
			} finally {
				history.preserveUrl = false;
			}
		}
		mergeParams(params) {
			this.requestParams.merge(params);
		}
		interrupt() {
			if (!this.requestParams.wasCancelledAtAll()) this.requestParams.markAsCancelled({
				cancelled: false,
				interrupted: true
			});
		}
		getPageResponse() {
			const data = this.getDataFromResponse(this.response.data);
			if (typeof data === "object") return this.response.data = {
				...data,
				flash: data.flash ?? {},
				rescuedProps: data.rescuedProps ?? []
			};
			return this.response.data = data;
		}
		async handleNonInertiaResponse() {
			if (this.isInertiaRedirect()) {
				router.visit(this.getHeader("x-inertia-redirect"), {
					...this.requestParams.all(),
					method: "get",
					data: {}
				});
				return;
			}
			if (this.isLocationVisit()) {
				const locationUrl = hrefToUrl(this.getHeader("x-inertia-location"));
				setHashIfSameUrl(this.requestParams.all().url, locationUrl);
				return this.locationVisit(locationUrl);
			}
			const response = {
				...this.response,
				data: this.getDataFromResponse(this.response.data)
			};
			if (this.requestParams.all().onHttpException(response) === false) return;
			if (fireHttpExceptionEvent(response)) return dialog_default.show(response.data);
		}
		isInertiaResponse() {
			return this.hasHeader("x-inertia");
		}
		isHttpException() {
			return this.response.status >= 400;
		}
		hasStatus(status2) {
			return this.response.status === status2;
		}
		getHeader(header) {
			return this.response.headers[header];
		}
		hasHeader(header) {
			return this.getHeader(header) !== void 0;
		}
		isInertiaRedirect() {
			return this.hasStatus(409) && this.hasHeader("x-inertia-redirect");
		}
		isLocationVisit() {
			return this.hasStatus(409) && this.hasHeader("x-inertia-location");
		}
		/**
		* @link https://inertiajs.com/redirects#external-redirects
		*/
		locationVisit(url) {
			try {
				if (typeof window === "undefined") return;
				const responseVersion = this.getHeader("x-inertia-version");
				const versionChange = !!responseVersion && responseVersion !== page$1.get().version;
				if (!fireLocationEvent(url, versionChange)) return;
				if (versionChange && this.requestParams.all().async) return;
				SessionStorage.set(SessionStorage.locationVisitKey, { preserveScroll: this.requestParams.all().preserveScroll === true });
				if (isSameUrlWithoutHash(window.location, url)) window.location.reload();
				else window.location.href = url.href;
			} catch (error) {
				return false;
			}
		}
		async setPage() {
			const pageResponse = this.getPageResponse();
			if (!this.shouldSetPage(pageResponse)) return Promise.resolve();
			this.response = await interceptors.processResponse(this.requestParams.all(), this.response);
			this.mergeProps(pageResponse);
			page$1.mergeOncePropsIntoResponse(pageResponse);
			this.preserveOptimisticProps(pageResponse);
			this.preserveEqualProps(pageResponse);
			await this.setRememberedState(pageResponse);
			if (this.requestParams.wasCancelledAtAll()) return;
			const currentPageUrl = hrefToUrl(page$1.get().url);
			const responseUrl = hrefToUrl(pageResponse.url);
			const leavesPage = this.requestParams.leavesPage(currentPageUrl, responseUrl);
			const keepsCurrentUrl = this.keepsCurrentUrl(currentPageUrl, responseUrl);
			this.requestParams.setPreserveOptions(pageResponse);
			const queryMethodData = this.queryMethodData(pageResponse);
			if (queryMethodData) pageResponse.queryMethodData = queryMethodData;
			pageResponse.url = history.preserveUrl || keepsCurrentUrl ? page$1.get().url : this.pageUrl(pageResponse);
			this.requestParams.all().onBeforeUpdate(pageResponse);
			fireBeforeUpdateEvent(pageResponse);
			const visit = this.requestParams.all();
			return page$1.set(pageResponse, {
				replace: visit.replace,
				preserveScroll: visit.preserveScroll,
				preserveState: visit.preserveState,
				viewTransition: visit.viewTransition,
				cached: visit.cached,
				visitId: visit.id,
				isCancelled: () => this.requestParams.wasCancelledAtAll(),
				onCommit: () => {
					this.pageApplied = true;
					if (leavesPage) eventHandler.fireInternalEvent("leavePage", currentPageUrl);
				}
			});
		}
		queryMethodData(pageResponse) {
			const { method, data, url, preserveUrl } = this.requestParams.all();
			if (!(method === "query" && !isFormData(data) && isSameUrlWithoutHash(hrefToUrl(pageResponse.url), url) && Object.keys(pageResponse.props.errors ?? {}).length === 0)) return;
			return this.requestParams.isQueryMethodReload() && preserveUrl ? page$1.get().queryMethodData : data;
		}
		getDataFromResponse(response) {
			if (typeof response !== "string") return response;
			try {
				return parsePage(response);
			} catch (error) {
				return response;
			}
		}
		shouldSetPage(pageResponse) {
			if (!this.requestParams.all().async) return true;
			if (this.originatingPage.component !== pageResponse.component) return true;
			if (this.originatingPage.component !== page$1.get().component) return false;
			const originatingUrl = hrefToUrl(this.originatingPage.url);
			const currentPageUrl = hrefToUrl(page$1.get().url);
			return originatingUrl.origin === currentPageUrl.origin && originatingUrl.pathname === currentPageUrl.pathname;
		}
		/**
		* A client visit, like the URL updates of <InfiniteScroll>, may change the query string while a reload of the
		* page is in flight. The reload then keeps that URL instead of putting the previous query string back.
		*/
		keepsCurrentUrl(currentPageUrl, responseUrl) {
			const visit = this.requestParams.all();
			if (!visit.async) return false;
			const originatingUrl = hrefToUrl(this.originatingPage.url);
			const reloadsOriginatingPage = isSameUrlWithoutHash(visit.url, originatingUrl);
			const urlChangedSince = !isSameUrlWithoutHash(currentPageUrl, originatingUrl);
			const landsOnCurrentPath = isSameUrlWithoutQueryOrHash(responseUrl, currentPageUrl);
			return reloadsOriginatingPage && urlChangedSince && landsOnCurrentPath;
		}
		pageUrl(pageResponse) {
			const responseUrl = hrefToUrl(pageResponse.url);
			if (pageResponse.preserveFragment) responseUrl.hash = this.requestParams.all().url.hash;
			else setHashIfSameUrl(this.requestParams.all().url, responseUrl);
			return responseUrl.pathname + responseUrl.search + responseUrl.hash;
		}
		preserveOptimisticProps(pageResponse) {
			if (!router.hasPendingOptimistic() && !this.isStaleOptimisticResponse()) return;
			for (const key of Object.keys(pageResponse.props)) if (page$1.hasBaseline(key)) {
				page$1.updateBaseline(key, pageResponse.props[key]);
				pageResponse.props[key] = page$1.get().props[key];
			}
		}
		isStaleOptimisticResponse() {
			return this.optimisticId !== null && page$1.hasConfirmedOptimisticAfter(this.optimisticId);
		}
		preserveEqualProps(pageResponse) {
			if (pageResponse.component !== page$1.get().component) return;
			const currentPageProps = page$1.get().props;
			Object.entries(pageResponse.props).forEach(([key, value]) => {
				if (isEqual(value, currentPageProps[key])) pageResponse.props[key] = currentPageProps[key];
			});
		}
		mergeProps(pageResponse) {
			if (!this.requestParams.isPartial() || pageResponse.component !== page$1.get().component) return;
			const propsToAppend = pageResponse.mergeProps || [];
			const propsToPrepend = pageResponse.prependProps || [];
			const propsToDeepMerge = pageResponse.deepMergeProps || [];
			const matchPropsOn = pageResponse.matchPropsOn || [];
			const mergeProp = (prop, shouldAppend) => {
				const currentProp = get(page$1.get().props, prop);
				const incomingProp = get(pageResponse.props, prop);
				if (Array.isArray(incomingProp)) {
					const newArray = this.mergeOrMatchItems(currentProp || [], incomingProp, prop, matchPropsOn, shouldAppend);
					set(pageResponse.props, prop, newArray);
				} else if (typeof incomingProp === "object" && incomingProp !== null) {
					const newObject = {
						...currentProp || {},
						...incomingProp
					};
					set(pageResponse.props, prop, newObject);
				}
			};
			propsToAppend.forEach((prop) => mergeProp(prop, true));
			propsToPrepend.forEach((prop) => mergeProp(prop, false));
			propsToDeepMerge.forEach((prop) => {
				const currentProp = get(page$1.get().props, prop);
				const incomingProp = get(pageResponse.props, prop);
				const deepMerge = (target, source, matchProp) => {
					if (Array.isArray(source)) return this.mergeOrMatchItems(target, source, matchProp, matchPropsOn);
					if (typeof source === "object" && source !== null) return Object.keys(source).reduce((acc, key) => {
						acc[key] = deepMerge(target ? target[key] : void 0, source[key], `${matchProp}.${key}`);
						return acc;
					}, { ...target });
					return source;
				};
				set(pageResponse.props, prop, deepMerge(currentProp, incomingProp, prop));
			});
			const nestedTopKeys = new Set([...this.requestParams.all().only, ...this.requestParams.all().except].filter((prop) => prop.includes(".")).map((prop) => prop.split(".")[0]));
			for (const key of nestedTopKeys) {
				const currentValue = page$1.get().props[key];
				if (this.isObject(currentValue) && this.isObject(pageResponse.props[key])) pageResponse.props[key] = this.deepMergeObjects(currentValue, pageResponse.props[key]);
			}
			pageResponse.props = {
				...page$1.get().props,
				...pageResponse.props
			};
			if (this.shouldPreserveErrors(pageResponse)) pageResponse.props.errors = page$1.get().props.errors;
			if (page$1.get().scrollProps) pageResponse.scrollProps = {
				...page$1.get().scrollProps || {},
				...pageResponse.scrollProps || {}
			};
			if (page$1.get().liveProps) pageResponse.liveProps = {
				...page$1.get().liveProps || {},
				...pageResponse.liveProps || {}
			};
			if (page$1.hasOnceProps()) pageResponse.onceProps = {
				...page$1.get().onceProps || {},
				...pageResponse.onceProps || {}
			};
			if (this.requestParams.isDeferredPropsRequest()) pageResponse.flash = { ...page$1.get().flash };
			const currentOriginalDeferred = page$1.get().initialDeferredProps;
			if (currentOriginalDeferred && Object.keys(currentOriginalDeferred).length > 0) pageResponse.initialDeferredProps = currentOriginalDeferred;
			pageResponse.rescuedProps = this.mergeRescuedProps(pageResponse);
		}
		mergeRescuedProps(pageResponse) {
			const currentRescued = page$1.get().rescuedProps ?? [];
			const incomingRescued = pageResponse.rescuedProps ?? [];
			const newRescued = new Set(currentRescued.filter((prop) => !partialReloadRequestsProp(this.requestParams.all(), prop)));
			incomingRescued.forEach((prop) => newRescued.add(prop));
			return Array.from(newRescued);
		}
		/**
		* The Laravel adapter shares validation errors via Inertia::always(), so responses
		* always include errors, even when empty. InfiniteScroll, WhenVisible and deferred
		* prop loading are async and should practically never reset them.
		*/
		shouldPreserveErrors(pageResponse) {
			if (!this.requestParams.all().preserveErrors) return false;
			const currentErrors = page$1.get().props.errors;
			if (!currentErrors || Object.keys(currentErrors).length === 0) return false;
			const responseErrors = pageResponse.props.errors;
			if (responseErrors && Object.keys(responseErrors).length > 0) return false;
			return true;
		}
		isObject(item) {
			return item && typeof item === "object" && !Array.isArray(item);
		}
		deepMergeObjects(target, source) {
			const result = { ...target };
			for (const key of Object.keys(source)) {
				const targetValue = target[key];
				const sourceValue = source[key];
				if (this.isObject(targetValue) && this.isObject(sourceValue)) result[key] = this.deepMergeObjects(targetValue, sourceValue);
				else result[key] = sourceValue;
			}
			return result;
		}
		mergeOrMatchItems(existingItems, newItems, matchProp, matchPropsOn, shouldAppend = true) {
			const items = Array.isArray(existingItems) ? existingItems : [];
			const matchingKey = matchPropsOn.find((key) => {
				return key.split(".").slice(0, -1).join(".") === matchProp;
			});
			if (!matchingKey) return shouldAppend ? [...items, ...newItems] : [...newItems, ...items];
			const uniqueProperty = matchingKey.split(".").pop() || "";
			const newItemsMap = /* @__PURE__ */ new Map();
			newItems.forEach((item) => {
				if (this.hasUniqueProperty(item, uniqueProperty)) newItemsMap.set(item[uniqueProperty], item);
			});
			return shouldAppend ? this.appendWithMatching(items, newItems, newItemsMap, uniqueProperty) : this.prependWithMatching(items, newItems, newItemsMap, uniqueProperty);
		}
		appendWithMatching(existingItems, newItems, newItemsMap, uniqueProperty) {
			const updatedExisting = existingItems.map((item) => {
				if (this.hasUniqueProperty(item, uniqueProperty) && newItemsMap.has(item[uniqueProperty])) return newItemsMap.get(item[uniqueProperty]);
				return item;
			});
			const newItemsToAdd = newItems.filter((item) => {
				if (!this.hasUniqueProperty(item, uniqueProperty)) return true;
				return !existingItems.some((existing) => this.hasUniqueProperty(existing, uniqueProperty) && existing[uniqueProperty] === item[uniqueProperty]);
			});
			return [...updatedExisting, ...newItemsToAdd];
		}
		prependWithMatching(existingItems, newItems, newItemsMap, uniqueProperty) {
			const untouchedExisting = existingItems.filter((item) => {
				if (this.hasUniqueProperty(item, uniqueProperty)) return !newItemsMap.has(item[uniqueProperty]);
				return true;
			});
			return [...newItems, ...untouchedExisting];
		}
		hasUniqueProperty(item, property) {
			return item && typeof item === "object" && property in item;
		}
		async setRememberedState(pageResponse) {
			const rememberedState = await history.getState(history.rememberedState, {});
			if (this.requestParams.all().preserveState && rememberedState && pageResponse.component === page$1.get().component) pageResponse.rememberedState = rememberedState;
		}
		getScopedErrors(errors) {
			if (!this.requestParams.all().errorBag) return errors;
			return errors[this.requestParams.all().errorBag || ""] || {};
		}
	};
	var Request = class _Request {
		constructor(params, page2, { optimisticId = null } = {}) {
			this.page = page2;
			this.requestParams = RequestParams.create(params);
			this.cancelToken = new AbortController();
			this.optimisticId = optimisticId;
		}
		page;
		response;
		cancelToken;
		requestParams;
		requestHasFinished = false;
		optimisticId;
		static create(params, page2, options) {
			return new _Request(params, page2, options);
		}
		isPrefetch() {
			return this.requestParams.isPrefetch();
		}
		getUrl() {
			return this.requestParams.all().url;
		}
		isOptimistic() {
			return this.optimisticId !== null;
		}
		isPendingOptimistic() {
			return this.isOptimistic() && (!this.response || !this.response.isProcessed());
		}
		async send() {
			trackPropRefresh(this.requestParams.all());
			this.requestParams.onCancelToken(() => {
				if (this.response) return;
				this.cancel({ cancelled: true });
			});
			let originallyPrefetch = false;
			let processedConfig;
			try {
				fireStartEvent(this.requestParams.all());
				this.requestParams.onStart();
				if (this.requestParams.all().prefetch) {
					this.requestParams.onPrefetching();
					firePrefetchingEvent(this.requestParams.all());
				}
				originallyPrefetch = this.requestParams.all().prefetch;
				const config2 = {
					method: this.requestParams.all().method,
					url: urlWithoutHash(this.requestParams.all().url).href,
					data: this.requestParams.data(),
					signal: this.cancelToken.signal,
					headers: this.getHeaders(),
					onUploadProgress: this.onProgress.bind(this)
				};
				if (containsBigInt(config2.data)) {
					config2.data = stringifyJson(config2.data);
					config2.headers = {
						"Content-Type": "application/json",
						...config2.headers
					};
				}
				processedConfig = await interceptors.processRequest(this.requestParams.all(), config2);
			} catch (error) {
				untrackPropRefresh(this.requestParams.all());
				throw error;
			}
			return http.getClient().request(processedConfig).then((response) => {
				this.response = Response.create(this.requestParams, response, this.page, this.optimisticId);
				return this.response.handle();
			}).catch((error) => {
				if (error instanceof HttpResponseError) {
					this.response = Response.create(this.requestParams, error.response, this.page, this.optimisticId);
					return this.response.handle();
				}
				return Promise.reject(error);
			}).catch((error) => {
				if (error instanceof HttpCancelledError) return;
				if (this.requestParams.all().onNetworkError(error) === false) return;
				if (fireNetworkErrorEvent(error)) {
					if (originallyPrefetch) this.requestParams.onPrefetchError(error);
					return Promise.reject(error);
				}
			}).finally(() => {
				this.finish();
				if (originallyPrefetch && this.response) this.requestParams.onPrefetchResponse(this.response);
			});
		}
		finish() {
			if (this.requestParams.wasCancelledAtAll()) return;
			this.requestParams.markAsFinished();
			this.fireFinishEvents();
		}
		fireFinishEvents() {
			if (this.requestHasFinished) return;
			this.requestHasFinished = true;
			untrackPropRefresh(this.requestParams.all());
			fireFinishEvent(this.requestParams.all());
			this.requestParams.onFinish();
		}
		cancel({ cancelled = false, interrupted = false }) {
			if (this.requestHasFinished) return;
			this.cancelToken.abort();
			this.requestParams.markAsCancelled({
				cancelled,
				interrupted
			});
			this.fireFinishEvents();
		}
		onProgress(progress3) {
			if (this.requestParams.data() instanceof FormData) {
				fireProgressEvent(progress3);
				this.requestParams.all().onProgress(progress3);
			}
		}
		getHeaders() {
			const headers = {
				...this.requestParams.headers(),
				Accept: "text/html, application/xhtml+xml",
				"X-Requested-With": "XMLHttpRequest",
				"X-Inertia": true
			};
			const page2 = page$1.get();
			if (page2.version) headers["X-Inertia-Version"] = page2.version;
			const onceProps = Object.entries(page2.onceProps || {}).filter(([, onceProp]) => {
				if (get(page2.props, onceProp.prop) === void 0) return false;
				return !onceProp.expiresAt || onceProp.expiresAt > Date.now();
			}).map(([key]) => key);
			if (onceProps.length > 0) headers["X-Inertia-Except-Once-Props"] = onceProps.join(",");
			return headers;
		}
	};
	var RequestStream = class {
		requests = [];
		maxConcurrent;
		interruptible;
		constructor({ maxConcurrent, interruptible }) {
			this.maxConcurrent = maxConcurrent;
			this.interruptible = interruptible;
		}
		send(request) {
			this.requests.push(request);
			request.send().finally(() => {
				this.requests = this.requests.filter((r) => r !== request);
			});
		}
		interruptInFlight() {
			this.cancel({ interrupted: true }, false);
		}
		cancelInFlight(options = {}) {
			const shouldCancel = typeof options === "function" ? options : (request) => {
				const { prefetch = true, optimistic = true } = options;
				return (prefetch || !request.isPrefetch()) && (optimistic || !request.isOptimistic());
			};
			this.requests.filter(shouldCancel).forEach((request) => request.cancel({ cancelled: true }));
		}
		cancel({ cancelled = false, interrupted = false } = {}, force = false) {
			if (!force && !this.shouldCancel()) return;
			this.requests.shift()?.cancel({
				cancelled,
				interrupted
			});
		}
		shouldCancel() {
			return this.interruptible && this.requests.length >= this.maxConcurrent;
		}
		hasPendingOptimistic() {
			return this.requests.some((request) => request.isPendingOptimistic());
		}
	};
	var noop$1 = () => {};
	var Router = class {
		syncRequestStream = new RequestStream({
			maxConcurrent: 1,
			interruptible: true
		});
		asyncRequestStream = new RequestStream({
			maxConcurrent: Infinity,
			interruptible: false
		});
		clientVisitQueue = new Queue();
		pendingOptimisticCallback = void 0;
		init({ initialPage, resolveComponent, swapComponent, onFlash }) {
			page$1.init({
				initialPage,
				resolveComponent,
				swapComponent,
				onFlash
			});
			InitialVisit.handle();
			eventHandler.init();
			eventHandler.on("missingHistoryItem", () => {
				if (typeof window !== "undefined") this.visit(window.location.href, {
					preserveState: true,
					preserveScroll: true,
					replace: true
				});
			});
			eventHandler.on("loadDeferredProps", (deferredProps) => {
				this.loadDeferredProps(deferredProps);
			});
			eventHandler.on("leavePage", (pageUrl) => {
				this.cancelAsyncRequestsFor(pageUrl);
			});
			eventHandler.on("historyQuotaExceeded", (url) => {
				window.location.href = url;
			});
		}
		optimistic(callback) {
			this.pendingOptimisticCallback = callback;
			return this;
		}
		get(url, data = {}, options = {}) {
			return this.visit(url, {
				...options,
				method: "get",
				data
			});
		}
		post(url, data = {}, options = {}) {
			return this.visit(url, {
				preserveState: true,
				...options,
				method: "post",
				data
			});
		}
		put(url, data = {}, options = {}) {
			return this.visit(url, {
				preserveState: true,
				...options,
				method: "put",
				data
			});
		}
		patch(url, data = {}, options = {}) {
			return this.visit(url, {
				preserveState: true,
				...options,
				method: "patch",
				data
			});
		}
		delete(url, options = {}) {
			return this.visit(url, {
				preserveState: true,
				...options,
				method: "delete"
			});
		}
		query(url, data = {}, options = {}) {
			return this.visit(url, {
				preserveState: true,
				...options,
				method: "query",
				data
			});
		}
		reload(options = {}) {
			return this.doReload(options);
		}
		doReload(options = {}) {
			if (typeof window === "undefined") return;
			const queryMethodData = options.method || isFormData(options.data) ? void 0 : page$1.get().queryMethodData;
			const queryMethodOptions = queryMethodData ? {
				method: "query",
				data: {
					...queryMethodData,
					...options.data
				},
				queryMethodReload: true
			} : {};
			return this.visit(window.location.href, {
				...options,
				...queryMethodOptions,
				preserveScroll: true,
				preserveState: true,
				async: true,
				headers: {
					...options.headers || {},
					"Cache-Control": "no-cache"
				}
			});
		}
		remember(data, key = "default") {
			history.remember(data, key);
		}
		restore(key = "default") {
			return history.restore(key);
		}
		on(type, callback) {
			if (typeof window === "undefined") return () => {};
			return eventHandler.onGlobalEvent(type, callback);
		}
		once(type, callback) {
			if (typeof window === "undefined") return () => {};
			const remove2 = this.on(type, (event) => {
				remove2();
				return callback(event);
			});
			return remove2;
		}
		hasPendingOptimistic() {
			return this.asyncRequestStream.hasPendingOptimistic();
		}
		get activePolls() {
			return polls.count;
		}
		cancelAll({ async = true, prefetch = true, sync = true } = {}) {
			if (async) {
				this.asyncRequestStream.cancelInFlight({ prefetch });
				prefetchedRequests.interruptInFlight({ async: true });
			}
			if (sync) {
				this.syncRequestStream.cancelInFlight();
				prefetchedRequests.interruptInFlight({ async: false });
			}
		}
		/**
		* Cancels the in-flight requests for a page we're leaving, like deferred props, partial reloads and polls.
		* Prefetches, optimistic requests, and background async visits to other pages are left untouched.
		*/
		cancelAsyncRequestsFor(pageUrl) {
			this.asyncRequestStream.cancelInFlight((request) => !request.isPrefetch() && !request.isOptimistic() && isSameUrlWithoutQueryOrHash(request.getUrl(), pageUrl));
		}
		poll(interval, requestOptions = {}, options = {}) {
			return polls.add(interval, ({ onStart, onFinish }) => {
				const resolved = typeof requestOptions === "function" ? requestOptions() : requestOptions;
				this.doReload({
					poll: true,
					preserveErrors: true,
					...resolved,
					onCancelToken: (token) => {
						onStart(token.cancel);
						resolved.onCancelToken?.(token);
					},
					onFinish: (visit) => {
						onFinish();
						resolved.onFinish?.(visit);
					}
				});
			}, {
				autoStart: options.autoStart ?? true,
				background: options.background,
				keepAlive: options.keepAlive ?? false,
				mode: options.mode
			});
		}
		visit(href, options = {}) {
			options.optimistic = options.optimistic ?? this.pendingOptimisticCallback;
			this.pendingOptimisticCallback = void 0;
			if (options.optimistic) options.async = options.async ?? true;
			const visit = this.getPendingVisit(href, {
				...options,
				showProgress: options.showProgress ?? (!options.async || !!options.optimistic)
			});
			const events = this.getVisitEvents(options);
			if (events.onBefore(visit) === false || !fireBeforeEvent(visit)) return;
			if (!visit.async) {
				this.syncRequestStream.interruptInFlight();
				prefetchedRequests.interruptInFlight({ async: false });
			}
			let optimisticId = null;
			if (options.optimistic) {
				optimisticId = page$1.nextOptimisticId();
				this.applyOptimisticUpdate(options.optimistic, events, optimisticId);
			}
			if (!page$1.isCleared() && !visit.preserveUrl) Scroll.save();
			const requestParams = {
				...visit,
				...events
			};
			const sendRequest = () => {
				const prefetched = prefetchedRequests.get(requestParams);
				if (prefetched) {
					progress.reveal(prefetched.inFlight);
					prefetchedRequests.use(prefetched, requestParams);
				} else {
					progress.reveal(true);
					(visit.async ? this.asyncRequestStream : this.syncRequestStream).send(Request.create(requestParams, page$1.get(), { optimisticId }));
				}
			};
			if (Array.isArray(visit.component)) {
				console.error(`The "component" prop received an array of components (${visit.component.join(", ")}), but only a single component string is supported for instant visits. Pass an explicit component name instead.`);
				visit.component = null;
			}
			if (visit.component) history.processQueue().then(() => {
				this.performInstantSwap(visit).then(() => {
					requestParams.preserveScroll = true;
					requestParams.preserveState = true;
					requestParams.replace = true;
					requestParams.viewTransition = false;
					sendRequest();
				});
			});
			else sendRequest();
		}
		getCached(href, options = {}) {
			return prefetchedRequests.findCached(this.getPrefetchParams(href, options));
		}
		flush(href, options = {}) {
			prefetchedRequests.remove(this.getPrefetchParams(href, options));
		}
		flushAll() {
			prefetchedRequests.removeAll();
		}
		flushByCacheTags(tags) {
			prefetchedRequests.removeByTags(Array.isArray(tags) ? tags : [tags]);
		}
		getPrefetching(href, options = {}) {
			return prefetchedRequests.findInFlight(this.getPrefetchParams(href, options));
		}
		prefetch(href, options = {}, prefetchOptions = {}) {
			const visit = this.getPendingVisit(href, {
				...options,
				async: true,
				showProgress: false,
				prefetch: true,
				viewTransition: false
			});
			if (visit.method !== "get" && visit.method !== "query") throw new Error("Prefetch requests must use the GET or QUERY method");
			const visitUrl = visit.url.origin + visit.url.pathname + visit.url.search;
			const currentUrl = window.location.origin + window.location.pathname + window.location.search;
			if (visit.method === "get" && visitUrl === currentUrl) return;
			const events = this.getVisitEvents(options);
			if (events.onBefore(visit) === false || !fireBeforeEvent(visit)) return;
			progress.hide();
			this.asyncRequestStream.interruptInFlight();
			const requestParams = {
				...visit,
				...events
			};
			const ensureCurrentPageIsSet = () => {
				return new Promise((resolve) => {
					const checkIfPageIsDefined = () => {
						if (page$1.get()) resolve();
						else setTimeout(checkIfPageIsDefined, 50);
					};
					checkIfPageIsDefined();
				});
			};
			ensureCurrentPageIsSet().then(() => {
				prefetchedRequests.add(requestParams, (params) => {
					this.asyncRequestStream.send(Request.create(params, page$1.get()));
				}, {
					cacheFor: config$1.get("prefetch.cacheFor"),
					cacheTags: [],
					...prefetchOptions
				});
			});
		}
		clearHistory() {
			history.clear();
			prefetchedRequests.removeAll();
		}
		decryptHistory() {
			return history.decrypt();
		}
		resolveComponent(component, page2) {
			return page$1.resolve(component, page2);
		}
		replace(params) {
			this.clientVisit(params, { replace: true });
		}
		replaceProp(name, value, options) {
			this.replace({
				preserveScroll: true,
				preserveState: true,
				props(currentProps) {
					return setPathPreservingIdentity(currentProps, name, typeof value === "function" ? value(get(currentProps, name), currentProps) : value);
				},
				...options || {}
			});
		}
		appendToProp(name, value, options) {
			this.replaceProp(name, (currentValue, currentProps) => {
				const newValue = typeof value === "function" ? value(currentValue, currentProps) : value;
				if (!Array.isArray(currentValue)) currentValue = currentValue !== void 0 ? [currentValue] : [];
				return [...currentValue, newValue];
			}, options);
		}
		prependToProp(name, value, options) {
			this.replaceProp(name, (currentValue, currentProps) => {
				const newValue = typeof value === "function" ? value(currentValue, currentProps) : value;
				if (!Array.isArray(currentValue)) currentValue = currentValue !== void 0 ? [currentValue] : [];
				return [newValue, ...currentValue];
			}, options);
		}
		push(params) {
			this.clientVisit(params);
		}
		flash(keyOrData, value) {
			const current = page$1.get().flash;
			let flash;
			if (typeof keyOrData === "function") flash = keyOrData(current);
			else if (typeof keyOrData === "string") flash = {
				...current,
				[keyOrData]: value
			};
			else if (keyOrData && Object.keys(keyOrData).length) flash = {
				...current,
				...keyOrData
			};
			else return;
			page$1.setFlash(flash);
			if (Object.keys(flash).length) fireFlashEvent(flash);
		}
		clientVisit(params, { replace = false } = {}) {
			this.clientVisitQueue.add(() => this.performClientVisit(params, { replace }));
		}
		performClientVisit(params, { replace = false } = {}) {
			const current = page$1.get();
			const onceProps = typeof params.props === "function" ? Object.fromEntries(Object.values(current.onceProps ?? {}).map((onceProp) => [onceProp.prop, get(current.props, onceProp.prop)])) : {};
			const props = typeof params.props === "function" ? params.props(current.props, onceProps) : params.props ?? current.props;
			const flash = typeof params.flash === "function" ? params.flash(current.flash) : params.flash;
			const { viewTransition, preserveFlash, onError, onFinish, onFlash, onSuccess, ...pageParams } = params;
			const page2 = {
				...current,
				clearHistory: false,
				...pageParams,
				flash: preserveFlash ? current.flash : flash ?? {},
				props
			};
			if (page2.component !== current.component || !isSameUrlWithoutQueryOrHash(hrefToUrl(page2.url), hrefToUrl(current.url))) delete page2.queryMethodData;
			const preserveScroll = RequestParams.resolvePreserveOption(params.preserveScroll ?? false, page2);
			const preserveState = RequestParams.resolvePreserveOption(params.preserveState ?? false, page2);
			const visitId = this.createVisitId();
			const currentPageUrl = hrefToUrl(current.url);
			if (!isSameUrlWithoutQueryOrHash(hrefToUrl(page2.url), currentPageUrl)) this.cancelAsyncRequestsFor(currentPageUrl);
			return page$1.set(page2, {
				replace,
				preserveScroll,
				preserveState,
				viewTransition,
				clientSide: true,
				visitId
			}).then(() => {
				fireClientVisitEvent(page$1.get(), {
					replace,
					visitId
				});
				const currentFlash = page$1.get().flash;
				if (!preserveFlash && Object.keys(currentFlash).length > 0) {
					fireFlashEvent(currentFlash);
					onFlash?.(currentFlash);
				}
				const errors = page$1.get().props.errors || {};
				if (Object.keys(errors).length === 0) {
					onSuccess?.(page$1.get());
					return;
				}
				const scopedErrors = params.errorBag ? errors[params.errorBag || ""] || {} : errors;
				onError?.(scopedErrors);
			}).finally(() => onFinish?.(params));
		}
		performInstantSwap(visit) {
			const current = page$1.get();
			const sharedProps = Object.fromEntries((current.sharedProps ?? []).filter((key) => key in current.props).map((key) => [key, current.props[key]]));
			const resolvedPageProps = typeof visit.pageProps === "function" ? visit.pageProps(cloneDeep$1(current.props), cloneDeep$1(sharedProps)) : visit.pageProps;
			const intermediateProps = resolvedPageProps !== null ? { ...resolvedPageProps } : { ...sharedProps };
			const onceProps = this.preserveOncePropsOnInstantVisit(current, intermediateProps);
			const intermediatePage = {
				component: visit.component,
				url: visit.url.pathname + visit.url.search + visit.url.hash,
				version: current.version,
				props: {
					...intermediateProps,
					errors: {}
				},
				flash: {},
				rescuedProps: [],
				clearHistory: false,
				encryptHistory: current.encryptHistory,
				sharedProps: current.sharedProps,
				onceProps,
				rememberedState: {}
			};
			return page$1.set(intermediatePage, {
				replace: visit.replace,
				preserveScroll: RequestParams.resolvePreserveOption(visit.preserveScroll, intermediatePage),
				preserveState: false,
				viewTransition: visit.viewTransition,
				visitId: visit.id
			});
		}
		/**
		* Once props are remembered client-side, so the placeholder page must preserve their values
		* and registry. Otherwise the swap discards the value, and an in-flight prefetch that already
		* claimed the prop resolves with nothing to restore it from.
		*/
		preserveOncePropsOnInstantVisit(current, props) {
			const onceProps = {};
			Object.entries(current.onceProps ?? {}).forEach(([key, onceProp]) => {
				const currentValue = get(current.props, onceProp.prop);
				if (currentValue === void 0) return;
				const providedValue = get(props, onceProp.prop);
				if (providedValue !== void 0 && !isEqual(providedValue, currentValue)) return;
				set(props, onceProp.prop, currentValue);
				onceProps[key] = onceProp;
			});
			return onceProps;
		}
		getPrefetchParams(href, options) {
			return {
				...this.getPendingVisit(href, {
					...options,
					async: true,
					showProgress: false,
					prefetch: true,
					viewTransition: false
				}),
				...this.getVisitEvents(options)
			};
		}
		createVisitId() {
			return uid();
		}
		getPendingVisit(href, options) {
			if (isUrlMethodPair(href)) {
				const urlMethodPair = href;
				href = urlMethodPair.url;
				options.method = options.method ?? urlMethodPair.method;
			}
			const defaultVisitOptionsCallback = config$1.get("visitOptions");
			const configuredOptions = defaultVisitOptionsCallback ? defaultVisitOptionsCallback(href.toString(), cloneDeep$1(options)) || {} : {};
			const mergedOptions = {
				method: "get",
				data: {},
				replace: false,
				preserveScroll: false,
				preserveState: false,
				only: [],
				except: [],
				headers: {},
				errorBag: "",
				forceFormData: false,
				queryStringArrayFormat: "brackets",
				async: false,
				showProgress: true,
				fresh: false,
				reset: [],
				preserveUrl: false,
				preserveErrors: false,
				prefetch: false,
				invalidateCacheTags: [],
				viewTransition: false,
				component: null,
				pageProps: null,
				cached: false,
				...stripTopLevelUndefined(options),
				...stripTopLevelUndefined(configuredOptions)
			};
			const [url, _data] = transformUrlAndData(href, mergedOptions.data, mergedOptions.method, mergedOptions.forceFormData, mergedOptions.queryStringArrayFormat);
			const visit = {
				id: this.createVisitId(),
				cancelled: false,
				completed: false,
				interrupted: false,
				...mergedOptions,
				url,
				data: _data
			};
			if (visit.prefetch) visit.headers["Purpose"] = "prefetch";
			return visit;
		}
		getVisitEvents(options) {
			return {
				onCancelToken: options.onCancelToken || noop$1,
				onBefore: options.onBefore || noop$1,
				onBeforeUpdate: options.onBeforeUpdate || noop$1,
				onStart: options.onStart || noop$1,
				onProgress: options.onProgress || noop$1,
				onFinish: options.onFinish || noop$1,
				onCancel: options.onCancel || noop$1,
				onSuccess: options.onSuccess || noop$1,
				onError: options.onError || noop$1,
				onHttpException: options.onHttpException || noop$1,
				onNetworkError: options.onNetworkError || noop$1,
				onFlash: options.onFlash || noop$1,
				onPrefetched: options.onPrefetched || noop$1,
				onPrefetching: options.onPrefetching || noop$1
			};
		}
		applyOptimisticUpdate(optimistic, events, id) {
			const currentProps = page$1.get().props;
			const optimisticProps = optimistic(cloneDeep$1(currentProps));
			if (!optimisticProps) return;
			const changedKeys = [];
			for (const key of Object.keys(optimisticProps)) if (!isEqual(currentProps[key], optimisticProps[key])) changedKeys.push(key);
			if (changedKeys.length === 0) return;
			const component = page$1.get().component;
			for (const key of changedKeys) page$1.setBaseline(key, cloneDeep$1(currentProps[key]));
			page$1.registerOptimistic(id, optimistic);
			page$1.setPropsQuietly({
				...currentProps,
				...optimisticProps
			});
			let shouldRestore = true;
			const originalOnSuccess = events.onSuccess;
			events.onSuccess = (page2) => {
				shouldRestore = false;
				page$1.markOptimisticConfirmed(id);
				return originalOnSuccess(page2);
			};
			const originalOnFinish = events.onFinish;
			events.onFinish = (visit) => {
				page$1.unregisterOptimistic(id);
				if (shouldRestore && page$1.get().component === component) {
					const replayedProps = page$1.replayOptimistics();
					if (Object.keys(replayedProps).length > 0) page$1.setPropsQuietly({
						...page$1.get().props,
						...replayedProps
					});
				}
				if (page$1.pendingOptimisticCount() === 0) page$1.clearOptimisticState();
				return originalOnFinish(visit);
			};
		}
		loadDeferredProps(deferred) {
			if (deferred) Object.values(deferred).forEach((props) => {
				this.doReload({
					only: props,
					deferredProps: true,
					preserveErrors: true
				});
			});
			clearPendingDeferredProps();
		}
	};
	var UseFormUtils = class {
		/**
		* Creates a callback that returns a UrlMethodPair.
		*
		* createWayfinderCallback(urlMethodPair)
		* createWayfinderCallback(method, url)
		* createWayfinderCallback(() => urlMethodPair)
		* createWayfinderCallback(() => method, () => url)
		*/
		static createWayfinderCallback(...args) {
			return () => {
				if (args.length === 1) return isUrlMethodPair(args[0]) ? args[0] : args[0]();
				return {
					method: typeof args[0] === "function" ? args[0]() : args[0],
					url: typeof args[1] === "function" ? args[1]() : args[1]
				};
			};
		}
		/**
		* Parses all useForm() arguments into { rememberKey, data, precognitionEndpoint }.
		*
		* useForm()
		* useForm(data)
		* useForm(rememberKey, data)
		* useForm(method, url, data)
		* useForm(urlMethodPair, data)
		*
		*/
		static parseUseFormArguments(...args) {
			if (args.length === 0) return {
				rememberKey: null,
				data: {},
				precognitionEndpoint: null
			};
			if (args.length === 1) return {
				rememberKey: null,
				data: args[0],
				precognitionEndpoint: null
			};
			if (args.length === 2) {
				if (typeof args[0] === "string" || args[0] === null || args[0] === void 0) return {
					rememberKey: args[0] ?? null,
					data: args[1],
					precognitionEndpoint: null
				};
				return {
					rememberKey: null,
					data: args[1],
					precognitionEndpoint: this.createWayfinderCallback(args[0])
				};
			}
			return {
				rememberKey: null,
				data: args[2],
				precognitionEndpoint: this.createWayfinderCallback(args[0], args[1])
			};
		}
		/**
		* Parses all submission arguments into { method, url, options }.
		* It uses the Precognition endpoint if no explicit method/url are provided.
		*
		* form.submit(method, url)
		* form.submit(method, url, options)
		* form.submit(urlMethodPair)
		* form.submit(urlMethodPair, options)
		* form.submit()
		* form.submit(options)
		*/
		static parseSubmitArguments(args, precognitionEndpoint) {
			if (args.length === 3 || args.length === 2 && typeof args[0] === "string") return {
				method: args[0],
				url: args[1],
				options: args[2] ?? {}
			};
			if (isUrlMethodPair(args[0])) return {
				...args[0],
				options: args[1] ?? {}
			};
			return {
				...precognitionEndpoint(),
				options: args[0] ?? {}
			};
		}
		/**
		* Merges headers into the Precognition validate() arguments.
		*/
		static mergeHeadersForValidation(field, config2, headers) {
			const merge = (config3) => {
				config3.headers = {
					...headers ?? {},
					...config3.headers ?? {}
				};
				return config3;
			};
			if (field && typeof field === "object" && !("target" in field)) field = merge(field);
			else if (config2 && typeof config2 === "object") config2 = merge(config2);
			else if (typeof field === "string") config2 = merge(config2 ?? {});
			else field = merge(field ?? {});
			return [field, config2];
		}
	};
	var serverHeadProviderId = "server";
	function ensureElementHasInertiaAttribute(element, index) {
		if (element.match(/\sdata-inertia(=|\s|>)/)) return element;
		return element.replace(/^<([a-zA-Z][^\s/>]*)/, `<$1 data-inertia="server-head-${index}"`);
	}
	function resolveServerHead(page2, serverHead) {
		if (!serverHead) return [];
		const elements = typeof serverHead === "function" ? serverHead(page2) : page2.props[serverHead === true ? "head" : serverHead];
		if (!Array.isArray(elements)) return [];
		return elements.map((element) => typeof element === "string" ? element.trim() : element).filter((element) => typeof element === "string" && element.length > 0).map(ensureElementHasInertiaAttribute);
	}
	var Renderer = {
		buildDOMElement(tag) {
			const template = document.createElement("template");
			template.innerHTML = tag;
			const node = template.content.firstChild;
			if (!tag.startsWith("<script ")) return node;
			const script = document.createElement("script");
			script.innerHTML = node.innerHTML;
			node.getAttributeNames().forEach((name) => {
				script.setAttribute(name, node.getAttribute(name) || "");
			});
			return script;
		},
		isInertiaManagedElement(element) {
			return element.nodeType === Node.ELEMENT_NODE && element.getAttribute("data-inertia") !== null;
		},
		findMatchingElementIndex(element, elements) {
			const key = element.getAttribute("data-inertia");
			if (key !== null) return elements.findIndex((element2) => element2.getAttribute("data-inertia") === key);
			return -1;
		},
		update: debounce(function(elements) {
			const sourceElements = elements.map((element) => this.buildDOMElement(element));
			const targetElements = Array.from(document.head.childNodes).filter((element) => this.isInertiaManagedElement(element));
			if (sourceElements.some((element) => element instanceof HTMLTitleElement)) document.head.querySelectorAll("title:not([data-inertia])").forEach((title) => title.remove());
			targetElements.forEach((targetElement) => {
				const index = this.findMatchingElementIndex(targetElement, sourceElements);
				if (index === -1) {
					targetElement.remove();
					return;
				}
				const sourceElement = sourceElements.splice(index, 1)[0];
				if (sourceElement && !targetElement.isEqualNode(sourceElement)) targetElement.replaceWith(sourceElement);
			});
			sourceElements.forEach((element) => {
				document.head.appendChild(element);
			});
		}, 1)
	};
	function createHeadManager(isServer3, titleCallback, onUpdate, initialServerHead = []) {
		const states = initialServerHead.length ? { [serverHeadProviderId]: initialServerHead } : {};
		let lastProviderId = 0;
		function connect() {
			const id = lastProviderId += 1;
			states[id] = [];
			return id.toString();
		}
		function disconnect(id) {
			if (id === null || Object.keys(states).indexOf(id) === -1) return;
			delete states[id];
			commit();
		}
		function reconnect(id) {
			if (Object.keys(states).indexOf(id) === -1) states[id] = [];
		}
		function update(id, elements = []) {
			if (id !== null && Object.keys(states).indexOf(id) > -1) states[id] = elements;
			commit();
		}
		function updateServerHead(elements = []) {
			if (elements.length) states[serverHeadProviderId] = elements;
			else delete states[serverHeadProviderId];
			commit();
		}
		function collect() {
			const title = titleCallback("");
			const serverHead = states[serverHeadProviderId] || [];
			const providerHead = Object.keys(states).filter((id) => id !== serverHeadProviderId).flatMap((id) => states[id]);
			const defaults = { ...title ? { title: `<title data-inertia="">${title}</title>` } : {} };
			const elements = serverHead.concat(providerHead).reduce((carry, element) => {
				if (element.indexOf("<") === -1) return carry;
				if (element.indexOf("<title ") === 0) {
					const title2 = element.match(/(<title [^>]+>)(.*?)(<\/title>)/s);
					carry.title = title2 ? `${title2[1]}${titleCallback(title2[2])}${title2[3]}` : element;
					return carry;
				}
				const match = element.match(/ data-inertia=(["'])[^"']+\1/);
				if (match) carry[match[0]] = element;
				else carry[Object.keys(carry).length] = element;
				return carry;
			}, defaults);
			return Object.values(elements);
		}
		function commit() {
			isServer3 ? onUpdate(collect()) : Renderer.update(collect());
		}
		commit();
		return {
			forceUpdate: commit,
			updateServerHead,
			createProvider: function() {
				const id = connect();
				return {
					reconnect: () => reconnect(id),
					update: (elements) => update(id, elements),
					disconnect: () => disconnect(id)
				};
			}
		};
	}
	new Queue();
	function createLayoutPropsStore() {
		let shared = {};
		let named = {};
		let snapshot = {
			shared,
			named
		};
		const listeners3 = /* @__PURE__ */ new Set();
		let pendingNotify = false;
		const updateSnapshot = () => {
			snapshot = {
				shared,
				named
			};
		};
		const notify2 = () => {
			if (pendingNotify) return;
			pendingNotify = true;
			queueMicrotask(() => {
				pendingNotify = false;
				listeners3.forEach((fn) => fn());
			});
		};
		return {
			set(props) {
				const merged = {
					...shared,
					...props
				};
				if (isEqual(shared, merged)) return;
				shared = merged;
				updateSnapshot();
				notify2();
			},
			setFor(name, props) {
				const current = named[name] || {};
				const merged = {
					...current,
					...props
				};
				if (isEqual(current, merged)) return;
				named = {
					...named,
					[name]: merged
				};
				updateSnapshot();
				notify2();
			},
			reset() {
				shared = {};
				named = {};
				updateSnapshot();
				notify2();
			},
			subscribe(callback) {
				listeners3.add(callback);
				return () => listeners3.delete(callback);
			},
			get: () => snapshot
		};
	}
	function isPlainObject(value) {
		return typeof value === "object" && value !== null && !Array.isArray(value);
	}
	function hasComponentKey(value) {
		return isPlainObject(value) && "component" in value;
	}
	function hasComponentEntry(value, isComponent) {
		return "component" in value && isComponent(value.component);
	}
	function isNamedLayouts(value, isComponent) {
		if (!isPlainObject(value) || isComponent(value) || hasComponentEntry(value, isComponent)) return false;
		return Object.values(value).every((v) => isComponent(v) || Array.isArray(v) && isComponent(v[0]) || hasComponentKey(v) && isComponent(v.component));
	}
	function isPropsObject(value, isComponent) {
		return isPlainObject(value) && !isComponent(value) && !hasComponentEntry(value, isComponent) && !isNamedLayouts(value, isComponent);
	}
	function isPropsObjectOrCallback(value, isComponent) {
		if (isPropsObject(value, isComponent)) return true;
		if (!isPlainObject(value) || isComponent(value) || hasComponentEntry(value, isComponent)) return false;
		const values = Object.values(value);
		return values.length > 0 && values.every((v) => typeof v === "function");
	}
	function isTuple(value, isComponent) {
		return Array.isArray(value) && value.length === 2 && isComponent(value[0]) && isPlainObject(value[1]) && !isComponent(value[1]);
	}
	function extract(item, isComponent) {
		if (Array.isArray(item) && isComponent(item[0])) return {
			component: item[0],
			props: item[1] ?? {}
		};
		if (hasComponentKey(item) && isComponent(item.component)) return {
			component: item.component,
			props: item.props ?? {}
		};
		if (isComponent(item)) return {
			component: item,
			props: {}
		};
		throw new Error(`Invalid layout definition: received ${typeof item}`);
	}
	function normalizeLayouts(layout, isComponent, isRenderFunction) {
		if (!layout || isRenderFunction && isRenderFunction(layout)) return [];
		if (isNamedLayouts(layout, isComponent)) return Object.entries(layout).map(([name, value]) => ({
			...extract(value, isComponent),
			name
		}));
		if (isTuple(layout, isComponent)) return [{
			component: layout[0],
			props: layout[1] ?? {}
		}];
		if (Array.isArray(layout)) return layout.map((item) => extract(item, isComponent));
		if (hasComponentKey(layout) && isComponent(layout.component)) return [{
			component: layout.component,
			props: layout.props ?? {}
		}];
		if (isComponent(layout)) return [{
			component: layout,
			props: {}
		}];
		return [];
	}
	var liveChannelKey = (channel) => `${channel.type}:${channel.name}`;
	var resolver = null;
	var configured = false;
	http.onRequest((config2) => {
		const current = socketId.resolve();
		const headers = config2.headers ?? {};
		const alreadySet = Object.keys(headers).some((header) => header.toLowerCase() === "x-socket-id");
		if (current && !alreadySet && isSameOrigin(config2.url)) config2.headers = {
			...headers,
			"X-Socket-Id": current
		};
		return config2;
	});
	var socketId = {
		/**
		* Pass `null` to stop sending the socket id along with requests.
		*/
		resolveUsing(callback) {
			resolver = callback;
			configured = true;
		},
		/**
		* Register a resolver for an app that has not chosen one itself, whichever
		* order the two happen in. Clearing one with `null` counts as choosing.
		*/
		resolveUsingDefault(callback) {
			if (configured || resolver !== null) return;
			resolver = callback;
		},
		resolve() {
			return resolver?.() || null;
		}
	};
	var DEFAULT_THROTTLE = 1e3;
	var COLLECT_WINDOW = 32;
	var throttleWait = (throttle, flushedAt, now) => {
		return Math.max(0, throttle - (now - (flushedAt ?? -Infinity)));
	};
	var subscriptionKey = (channel, event) => `${liveChannelKey(channel)}::${event}`;
	var pageKey = (page2) => `${page2.component}::${page2.url}`;
	var isTransport = (live2) => {
		return typeof live2.subscribe === "function" || typeof live2.subscribeToChannel === "function";
	};
	var isChannelTransport = (transport) => {
		return typeof transport.subscribeToChannel === "function";
	};
	var envelope = (payload) => payload?.__inertia;
	var propValues = (payload) => {
		const props = envelope(payload)?.props;
		return props && typeof props === "object" ? props : {};
	};
	var liveEventName = (payload) => envelope(payload)?.event;
	var Live = class {
		transport = null;
		throttle = DEFAULT_THROTTLE;
		pauseWhenHidden = true;
		liveProps = {};
		subscriptions = /* @__PURE__ */ new Map();
		unsubscribers = /* @__PURE__ */ new Map();
		dirty = /* @__PURE__ */ new Set();
		flushedAt = /* @__PURE__ */ new Map();
		pending = null;
		incoming = /* @__PURE__ */ new Map();
		incomingPage = null;
		pendingWrite = null;
		/**
		* A second configure is ignored because existing listeners and subscriptions
		* have no disposal path for swapping transports.
		*/
		configure(live2) {
			if (typeof window === "undefined" || this.transport) return;
			const options = isTransport(live2) ? { transport: live2 } : live2;
			this.transport = options.transport;
			this.throttle = options.throttle ?? DEFAULT_THROTTLE;
			this.pauseWhenHidden = options.pauseWhenHidden ?? true;
			if (this.transport.socketId) socketId.resolveUsingDefault(this.transport.socketId.bind(this.transport));
			eventHandler.on("pageUpdated", (page2) => this.sync(page2));
			propRefreshes.onChange(() => this.scheduleFlush());
			visibility.onChange((hidden2) => {
				if (!hidden2) this.scheduleFlush();
			});
			let wasConnected = false;
			let hasConnected = false;
			this.transport.onStatusChange?.((connected) => {
				const reconnected = connected && !wasConnected && hasConnected;
				wasConnected = connected;
				hasConnected ||= connected;
				if (reconnected) {
					Object.keys(this.liveProps).filter((prop) => this.isRequested(prop)).forEach((prop) => this.markDirty(prop, { force: true }));
					this.scheduleFlush();
				}
			});
			if (page$1.get()) this.sync(page$1.get());
		}
		/**
		* A hidden tab is not worth a request, while a value a broadcast already
		* delivered is free to apply either way.
		*/
		isPaused() {
			return this.pauseWhenHidden && visibility.isHidden();
		}
		sync(page2) {
			const transport = this.transport;
			if (!transport) return;
			this.liveProps = page2.liveProps ?? {};
			const desired = /* @__PURE__ */ new Map();
			Object.entries(this.liveProps).forEach(([prop, entry]) => {
				entry.listeners.forEach(({ channel, events }) => {
					events.forEach((event) => {
						const key = subscriptionKey(channel, event);
						const existing = desired.get(key);
						if (existing) existing.props.add(prop);
						else desired.set(key, {
							channel,
							event,
							props: /* @__PURE__ */ new Set([prop])
						});
					});
				});
			});
			this.subscriptions = desired;
			const wanted = this.pendingSubscriptions(transport, desired);
			wanted.forEach((subscribe, key) => {
				if (this.unsubscribers.has(key)) return;
				this.unsubscribers.set(key, subscribe());
			});
			this.unsubscribers.forEach((unsubscribe, key) => {
				if (!wanted.has(key)) {
					unsubscribe();
					this.unsubscribers.delete(key);
				}
			});
			this.dirty.forEach((prop) => {
				if (!(prop in this.liveProps)) this.dirty.delete(prop);
			});
			if (this.incomingPage !== pageKey(page2)) {
				this.incoming.clear();
				this.flushedAt.clear();
				this.incomingPage = pageKey(page2);
			}
			this.incoming.forEach((_value, prop) => {
				if (!(prop in this.liveProps)) this.incoming.delete(prop);
			});
		}
		/**
		* Keyed by what the transport holds: one entry per channel for a channel
		* transport, which cannot route events of its own, and one per channel and
		* event for a transport that can.
		*/
		pendingSubscriptions(transport, desired) {
			const pending = /* @__PURE__ */ new Map();
			if (isChannelTransport(transport)) {
				desired.forEach(({ channel }) => {
					pending.set(liveChannelKey(channel), () => this.subscribeToChannel(transport, channel));
				});
				return pending;
			}
			desired.forEach(({ channel, event }, key) => {
				pending.set(key, () => transport.subscribe(channel, event, (payload) => this.handleEvent(key, payload)));
			});
			return pending;
		}
		subscribeToChannel(transport, channel) {
			const readEvent = transport.eventName?.bind(transport) ?? liveEventName;
			return transport.subscribeToChannel(channel, (payload) => {
				const event = readEvent(payload);
				if (event === void 0) return;
				this.handleEvent(subscriptionKey(channel, event), payload);
			});
		}
		handleEvent(key, payload) {
			const subscription = this.subscriptions.get(key);
			if (!subscription) return;
			const origin = envelope(payload)?.socketId;
			if (typeof origin === "string" && origin === socketId.resolve()) return;
			const props = Array.from(subscription.props).filter((prop) => this.isRequested(prop));
			if (props.length === 0) return;
			if (!fireLiveEvent({
				props,
				channel: subscription.channel,
				event: subscription.event,
				payload
			})) return;
			const values = propValues(payload);
			let received = false;
			props.forEach((prop) => {
				if (prop in values && !propRefreshes.isRefreshing(prop)) {
					this.dirty.delete(prop);
					this.incoming.set(prop, values[prop]);
					received = true;
					return;
				}
				this.incoming.delete(prop);
				this.markDirty(prop);
			});
			this.scheduleFlush();
			if (received) this.scheduleWrite();
		}
		/**
		* A prop the page has, or a request is still fetching, such as a deferred
		* prop on its way. An optional prop nobody asked for stays out of the page,
		* even though the server sends its listeners along.
		*/
		isRequested(prop) {
			return get(page$1.get().props, prop) !== void 0 || propRefreshes.isRefreshing(prop);
		}
		/**
		* Every write replaces the history entry, and one per event trips the
		* browser's rate limit, so a burst of events becomes a single write.
		*/
		scheduleWrite() {
			if (this.pendingWrite !== null || typeof window === "undefined") return;
			this.pendingWrite = window.setTimeout(() => {
				this.pendingWrite = null;
				this.write();
			}, COLLECT_WINDOW);
		}
		write() {
			const values = Array.from(this.incoming.entries());
			this.incoming.clear();
			if (values.length === 0) return;
			values.sort(([a], [b]) => toPath(a).length - toPath(b).length);
			router.replace({
				preserveScroll: true,
				preserveState: true,
				preserveFlash: true,
				props: (props) => values.reduce((carry, [path, value]) => setPathPreservingIdentity(carry, path, value), props)
			});
		}
		/**
		* Forcing a prop clears the throttle debt it owes, and nothing else. It stays
		* that prop's business, so forcing one never lets another skip its throttle.
		*/
		markDirty(prop, { force = false } = {}) {
			this.dirty.add(prop);
			if (force) this.flushedAt.delete(prop);
		}
		/**
		* Keeps whichever deadline comes first, so a prop that owes nothing never
		* waits out a slower neighbour's timer.
		*/
		scheduleFlush() {
			if (this.dirty.size === 0 || this.isPaused() || typeof window === "undefined") return;
			const wait = this.shortestWait();
			if (wait === null) return;
			const delay = Math.max(COLLECT_WINDOW, wait);
			const at = Date.now() + delay;
			if (this.pending && at >= this.pending.at) return;
			this.clearTimeout();
			this.pending = {
				at,
				timeoutId: window.setTimeout(() => {
					this.pending = null;
					this.attemptFlush();
				}, delay)
			};
		}
		/**
		* Null for a prop a request in flight already claims, since reloading it risks
		* overwriting fresher data with an older response.
		*/
		waitFor(prop, now) {
			if (propRefreshes.isRefreshing(prop)) return null;
			return throttleWait(this.throttleFor(prop), this.flushedAt.get(prop), now);
		}
		shortestWait() {
			const now = Date.now();
			const waits = Array.from(this.dirty).map((prop) => this.waitFor(prop, now)).filter((wait) => wait !== null);
			return waits.length > 0 ? Math.min(...waits) : null;
		}
		attemptFlush() {
			if (this.isPaused()) return;
			const now = Date.now();
			const ready = Array.from(this.dirty).filter((prop) => this.waitFor(prop, now) === 0);
			if (ready.length > 0) {
				ready.forEach((prop) => this.flushedAt.set(prop, now));
				this.flush(ready);
			}
			this.scheduleFlush();
		}
		flush(only) {
			only.forEach((prop) => this.dirty.delete(prop));
			router.reload({
				only,
				preserveErrors: true
			});
		}
		throttleFor(prop) {
			return this.liveProps[prop]?.throttle ?? this.throttle;
		}
		clearTimeout() {
			if (this.pending) {
				window.clearTimeout(this.pending.timeoutId);
				this.pending = null;
			}
		}
	};
	var live = new Live();
	var configureLive = (option) => live.configure(option);
	var baseComponentSelector = "nprogress";
	var usePopover;
	var progress2;
	var settings = {
		minimum: .08,
		easing: "linear",
		speed: 200,
		trickle: true,
		trickleSpeed: 200,
		showSpinner: true,
		barSelector: ".bar, [role=\"bar\"]",
		spinnerSelector: ".spinner, [role=\"spinner\"]",
		parent: "body",
		color: "#29d",
		includeCSS: true,
		popover: null,
		template: [
			"<div class=\"bar\">",
			"<div class=\"peg\"></div>",
			"</div>",
			"<div class=\"spinner\">",
			"<div class=\"spinner-icon\"></div>",
			"</div>"
		].join("")
	};
	var status = null;
	var hidden = false;
	var configure = (options) => {
		Object.assign(settings, options);
		usePopover = settings.popover ?? "popover" in HTMLElement.prototype;
		if (settings.includeCSS) injectCSS(settings.color);
		progress2 = document.createElement("div");
		progress2.id = baseComponentSelector;
		progress2.setAttribute("aria-hidden", "true");
		progress2.innerHTML = settings.template;
		if (usePopover) progress2.popover = "manual";
	};
	var set7 = (n) => {
		const started = isStarted();
		n = clamp(n, settings.minimum, 1);
		status = n === 1 ? null : n;
		const progress3 = render$1(!started);
		const bar = progress3.querySelector(settings.barSelector);
		const speed = settings.speed;
		const ease = settings.easing;
		progress3.offsetWidth;
		queue4((next) => {
			const barStyles = {
				transition: `all ${speed}ms ${ease}`,
				transform: `translate3d(${toBarPercentage(n)}%,0,0)`
			};
			for (const key in barStyles) bar.style[key] = barStyles[key];
			if (n !== 1) return setTimeout(next, speed);
			progress3.style.transition = "none";
			progress3.style.opacity = "1";
			progress3.offsetWidth;
			setTimeout(() => {
				progress3.style.transition = `all ${speed}ms linear`;
				progress3.style.opacity = "0";
				setTimeout(() => {
					remove();
					progress3.style.transition = "";
					progress3.style.opacity = "";
					next();
				}, speed);
			}, speed);
		});
	};
	var isStarted = () => typeof status === "number";
	var start = () => {
		if (!status) set7(0);
		const work = function() {
			setTimeout(function() {
				if (!status) return;
				increaseByRandom();
				work();
			}, settings.trickleSpeed);
		};
		if (settings.trickle) work();
	};
	var done = (force) => {
		if (!force && !status) return;
		increaseByRandom(.3 + .5 * Math.random());
		set7(1);
	};
	var increaseByRandom = (amount) => {
		const n = status;
		if (n === null) return start();
		if (n > 1) return;
		amount = typeof amount === "number" ? amount : (() => {
			const ranges = {
				.1: [0, .2],
				.04: [.2, .5],
				.02: [.5, .8],
				.005: [.8, .99]
			};
			for (const r in ranges) if (n >= ranges[r][0] && n < ranges[r][1]) return parseFloat(r);
			return 0;
		})();
		return set7(clamp(n + amount, 0, .994));
	};
	var render$1 = (fromStart) => {
		if (isRendered()) return document.getElementById(baseComponentSelector);
		document.documentElement.classList.add(`${baseComponentSelector}-busy`);
		const bar = progress2.querySelector(settings.barSelector);
		const perc = fromStart ? "-100" : toBarPercentage(status || 0);
		bar.style.transition = "all 0 linear";
		bar.style.transform = `translate3d(${perc}%,0,0)`;
		if (!settings.showSpinner) progress2.querySelector(settings.spinnerSelector)?.remove();
		if (usePopover) {
			document.body.appendChild(progress2);
			if (!hidden) progress2.showPopover();
		} else {
			const parent = getParent();
			if (parent !== document.body) parent.classList.add(`${baseComponentSelector}-custom-parent`);
			parent.appendChild(progress2);
			if (hidden) progress2.style.display = "none";
		}
		return progress2;
	};
	var getParent = () => {
		return document.querySelector(settings.parent);
	};
	var remove = () => {
		document.documentElement.classList.remove(`${baseComponentSelector}-busy`);
		if (usePopover && progress2?.isConnected) try {
			progress2.hidePopover();
		} catch {}
		if (!usePopover) getParent().classList.remove(`${baseComponentSelector}-custom-parent`);
		progress2?.remove();
	};
	var isRendered = () => {
		return document.getElementById(baseComponentSelector) !== null;
	};
	function clamp(n, min, max) {
		if (n < min) return min;
		if (n > max) return max;
		return n;
	}
	var toBarPercentage = (n) => (-1 + n) * 100;
	var queue4 = /* @__PURE__ */ (() => {
		const pending = [];
		const next = () => {
			const fn = pending.shift();
			if (fn) fn(next);
		};
		return (fn) => {
			pending.push(fn);
			if (pending.length === 1) next();
		};
	})();
	var injectCSS = (color) => {
		const element = document.createElement("style");
		const nonce = config$1.get("nonce");
		if (nonce) element.nonce = nonce;
		element.textContent = `
    #${baseComponentSelector} {
      pointer-events: none;
      background: none;
      border: none;
      margin: 0;
      padding: 0;
      overflow: visible;
      inset: unset;
      width: 100%;
      height: 0;
      position: fixed;
      top: 0;
      left: 0;
    }

    #${baseComponentSelector}::backdrop {
      display: none;
    }

    #${baseComponentSelector} .bar {
      background: ${color};

      position: fixed;
      z-index: 1031;
      top: 0;
      left: 0;

      width: 100%;
      height: 2px;
    }

    #${baseComponentSelector} .peg {
      display: block;
      position: absolute;
      right: 0px;
      width: 100px;
      height: 100%;
      box-shadow: 0 0 10px ${color}, 0 0 5px ${color};
      opacity: 1.0;

      transform: rotate(3deg) translate(0px, -4px);
    }

    #${baseComponentSelector} .spinner {
      display: block;
      position: fixed;
      z-index: 1031;
      top: 15px;
      right: 15px;
    }

    #${baseComponentSelector} .spinner-icon {
      width: 18px;
      height: 18px;
      box-sizing: border-box;

      border: solid 2px transparent;
      border-top-color: ${color};
      border-left-color: ${color};
      border-radius: 50%;

      animation: ${baseComponentSelector}-spinner 400ms linear infinite;
    }

    .${baseComponentSelector}-custom-parent {
      overflow: hidden;
      position: relative;
    }

    .${baseComponentSelector}-custom-parent #${baseComponentSelector} .spinner,
    .${baseComponentSelector}-custom-parent #${baseComponentSelector} .bar {
      position: absolute;
    }

    @keyframes ${baseComponentSelector}-spinner {
      0%   { transform: rotate(0deg); }
      100% { transform: rotate(360deg); }
    }
  `;
		document.head.appendChild(element);
	};
	var show = () => {
		hidden = false;
		if (!progress2?.isConnected) return;
		if (usePopover) try {
			progress2.showPopover();
		} catch {}
		else progress2.style.display = "";
	};
	var hide = () => {
		hidden = true;
		if (!progress2?.isConnected) return;
		if (usePopover) try {
			progress2.hidePopover();
		} catch {}
		else progress2.style.display = "none";
	};
	var progress_component_default = {
		configure,
		isStarted,
		done,
		set: set7,
		remove,
		start,
		status,
		show,
		hide
	};
	var Progress = class {
		hideCount = 0;
		start() {
			progress_component_default.start();
		}
		reveal(force = false) {
			this.hideCount = Math.max(0, this.hideCount - 1);
			if (force || this.hideCount === 0) progress_component_default.show();
		}
		hide() {
			this.hideCount++;
			progress_component_default.hide();
		}
		set(status2) {
			progress_component_default.set(Math.max(0, Math.min(1, status2)));
		}
		finish() {
			progress_component_default.done();
		}
		reset() {
			progress_component_default.set(0);
		}
		remove() {
			progress_component_default.done();
			progress_component_default.remove();
		}
		isStarted() {
			return progress_component_default.isStarted();
		}
		getStatus() {
			return progress_component_default.status;
		}
	};
	var progress = new Progress();
	function addEventListeners(delay) {
		document.addEventListener("inertia:start", (e) => handleStartEvent(e, delay));
		document.addEventListener("inertia:progress", handleProgressEvent);
	}
	function handleStartEvent(event, delay) {
		if (!event.detail.visit.showProgress) progress.hide();
		const timeout = setTimeout(() => progress.start(), delay);
		document.addEventListener("inertia:finish", (e) => finish(e, timeout), { once: true });
	}
	function handleProgressEvent(event) {
		if (progress.isStarted() && event.detail.progress?.percentage) progress.set(Math.max(progress.getStatus(), event.detail.progress.percentage / 100 * .9));
	}
	function finish(event, timeout) {
		clearTimeout(timeout);
		if (!progress.isStarted()) return;
		if (event.detail.visit.completed) progress.finish();
		else if (event.detail.visit.interrupted) progress.reset();
		else if (event.detail.visit.cancelled) progress.remove();
	}
	function setupProgress({ delay = 250, color = "#29d", includeCSS = true, showSpinner = false, popover = null } = {}) {
		addEventListeners(delay);
		progress_component_default.configure({
			showSpinner,
			includeCSS,
			color,
			popover
		});
	}
	function buildSSRBody(id, page2, html) {
		return `<script data-page="${id}" type="application/json">${stringifyPage(page2).replace(/\//g, "\\/").replace(/</g, "\\u003c")}<\/script><div data-server-rendered="true" id="${id}">${html}</div>`;
	}
	var router = new Router();
	/* NProgress, (c) 2013, 2014 Rico Sta. Cruz - http://ricostacruz.com/nprogress
	* @license MIT */
	// node_modules/@inertiajs/vue3/dist/index.js
	var HydrationContextKey = /* @__PURE__ */ Symbol("InertiaHydrationContext");
	function provideHydrationContext(hydrated) {
		provide(HydrationContextKey, hydrated);
	}
	var store = createLayoutPropsStore();
	var state = /* @__PURE__ */ ref(store.get());
	store.subscribe(() => {
		state.value = store.get();
	});
	function resetLayoutProps() {
		store.reset();
		state.value = store.get();
	}
	var remember_default = { created() {
		if (!this.$options.remember) return;
		if (Array.isArray(this.$options.remember)) this.$options.remember = { data: this.$options.remember };
		if (typeof this.$options.remember === "string") this.$options.remember = { data: [this.$options.remember] };
		if (typeof this.$options.remember.data === "string") this.$options.remember = { data: [this.$options.remember.data] };
		const rememberKey = this.$options.remember.key instanceof Function ? this.$options.remember.key.call(this) : this.$options.remember.key;
		const restored = router.restore(rememberKey);
		const rememberable = this.$options.remember.data.filter((key2) => {
			return !(this[key2] !== null && typeof this[key2] === "object" && this[key2].__rememberable === false);
		});
		const hasCallbacks = (key2) => {
			return this[key2] !== null && typeof this[key2] === "object" && typeof this[key2].__remember === "function" && typeof this[key2].__restore === "function";
		};
		rememberable.forEach((key2) => {
			if (this[key2] !== void 0 && restored !== void 0 && restored[key2] !== void 0) hasCallbacks(key2) ? this[key2].__restore(restored[key2]) : this[key2] = restored[key2];
			this.$watch(key2, () => {
				router.remember(rememberable.reduce((data, key3) => ({
					...data,
					[key3]: cloneDeep$1(hasCallbacks(key3) ? this[key3].__remember() : this[key3])
				}), {}), rememberKey);
			}, {
				immediate: true,
				deep: true
			});
		});
	} };
	function useFormState(options) {
		const { data: dataOption, rememberKey } = options;
		let { precognitionEndpoint } = options;
		const isDataFunction = typeof dataOption === "function";
		const resolveData = () => isDataFunction ? dataOption() : dataOption;
		const restored = rememberKey ? router.restore(rememberKey) : null;
		let defaults = cloneDeep$1(restored?.data ?? cloneDeep$1(resolveData()));
		let transform = (data) => data;
		let validatorRef = null;
		let withAllErrors = null;
		const withAllErrorsEnabled = () => withAllErrors ?? config.get("form.withAllErrors");
		let recentlySuccessfulTimeoutId;
		let defaultsCalledInOnSuccess = false;
		let rememberExcludeKeys = [];
		const typedForm = /* @__PURE__ */ reactive({
			...cloneDeep$1(defaults),
			isDirty: false,
			errors: {},
			hasErrors: false,
			processing: false,
			progress: null,
			wasSuccessful: false,
			recentlySuccessful: false,
			withPrecognition(...args) {
				precognitionEndpoint = UseFormUtils.createWayfinderCallback(...args);
				const formWithPrecognition = this;
				const validator = createValidator((client) => {
					const { method, url } = precognitionEndpoint();
					const transformedData = cloneDeep$1(transform(this.data()));
					return client[method](url, transformedData);
				}, cloneDeep$1(defaults));
				validatorRef = validator;
				validator.on("validatingChanged", () => {
					formWithPrecognition.validating = validator.validating();
				}).on("validatedChanged", () => {
					formWithPrecognition.__valid = validator.valid();
				}).on("touchedChanged", () => {
					formWithPrecognition.__touched = validator.touched();
				}).on("errorsChanged", () => {
					const validationErrors = withAllErrorsEnabled() ? validator.errors() : toSimpleValidationErrors(validator.errors());
					this.errors = {};
					this.setError(validationErrors);
					formWithPrecognition.__valid = validator.valid();
				});
				const tap = (value, callback) => {
					callback(value);
					return value;
				};
				Object.assign(formWithPrecognition, {
					__touched: [],
					__valid: [],
					validating: false,
					validator: () => validator,
					withAllErrors: () => tap(formWithPrecognition, () => withAllErrors = true),
					valid: (field) => formWithPrecognition.__valid.includes(field),
					invalid: (field) => field in this.errors,
					setValidationTimeout: (duration) => tap(formWithPrecognition, () => validator.setTimeout(duration)),
					validateFiles: () => tap(formWithPrecognition, () => validator.validateFiles()),
					withoutFileValidation: () => tap(formWithPrecognition, () => validator.withoutFileValidation()),
					touch: (field, ...fields) => {
						if (Array.isArray(field)) validator.touch(field);
						else if (typeof field === "string") validator.touch([field, ...fields]);
						else validator.touch(field);
						return formWithPrecognition;
					},
					touched: (field) => typeof field === "string" ? formWithPrecognition.__touched.includes(field) : formWithPrecognition.__touched.length > 0,
					validate: (field, config4) => {
						if (typeof field === "object" && !("target" in field)) {
							config4 = field;
							field = void 0;
						}
						if (field === void 0) validator.validate(config4);
						else {
							const fieldName = resolveName(field);
							const transformedData = transform(this.data());
							validator.validate(fieldName, get(transformedData, fieldName), config4);
						}
						return formWithPrecognition;
					},
					setErrors: (errors) => tap(formWithPrecognition, () => this.setError(errors)),
					forgetError: (field) => tap(formWithPrecognition, () => this.clearErrors(resolveName(field)))
				});
				return formWithPrecognition;
			},
			data() {
				return Object.keys(defaults).reduce((carry, key2) => {
					return set(carry, key2, get(this, key2));
				}, {});
			},
			transform(callback) {
				transform = callback;
				return this;
			},
			defaults(fieldOrFields, maybeValue) {
				if (isDataFunction) throw new Error("You cannot call `defaults()` when using a function to define your form data.");
				defaultsCalledInOnSuccess = true;
				if (typeof fieldOrFields === "undefined") {
					defaults = cloneDeep$1(this.data());
					this.isDirty = false;
				} else defaults = typeof fieldOrFields === "string" ? set(cloneDeep$1(defaults), fieldOrFields, maybeValue) : Object.assign({}, cloneDeep$1(defaults), fieldOrFields);
				validatorRef?.defaults(defaults);
				return this;
			},
			reset(...fields) {
				const clonedData = cloneDeep$1(isDataFunction ? cloneDeep$1(resolveData()) : defaults);
				if (fields.length === 0) {
					if (isDataFunction) defaults = clonedData;
					Object.assign(this, clonedData);
				} else fields.filter((key2) => has(clonedData, key2)).forEach((key2) => {
					if (isDataFunction) set(defaults, key2, get(clonedData, key2));
					set(this, key2, get(clonedData, key2));
				});
				validatorRef?.reset(...fields);
				return this;
			},
			setError(fieldOrFields, maybeValue) {
				const errors = typeof fieldOrFields === "string" ? { [fieldOrFields]: maybeValue } : fieldOrFields;
				Object.assign(this.errors, errors);
				this.hasErrors = Object.keys(this.errors).length > 0;
				validatorRef?.setErrors(errors);
				return this;
			},
			clearErrors(...fields) {
				this.errors = Object.keys(this.errors).reduce((carry, field) => ({
					...carry,
					...fields.length > 0 && !fields.includes(field) ? { [field]: this.errors[field] } : {}
				}), {});
				this.hasErrors = Object.keys(this.errors).length > 0;
				if (validatorRef) {
					if (fields.length === 0) validatorRef.setErrors({});
					else fields.forEach(validatorRef.forgetError);
				}
				return this;
			},
			resetAndClearErrors(...fields) {
				this.reset(...fields);
				this.clearErrors(...fields);
				return this;
			},
			__rememberable: rememberKey === null,
			__remember() {
				const formData = this.data();
				if (rememberExcludeKeys.length > 0) {
					const filtered = { ...formData };
					rememberExcludeKeys.forEach((k) => delete filtered[k]);
					return {
						data: filtered,
						errors: this.errors
					};
				}
				return {
					data: formData,
					errors: this.errors
				};
			},
			__restore(restored2) {
				Object.assign(this, restored2.data);
				this.setError(restored2.errors);
			}
		});
		if (restored?.errors) typedForm.setError(restored.errors);
		watch(typedForm, () => {
			typedForm.isDirty = !isEqual(typedForm.data(), defaults);
		}, {
			immediate: true,
			deep: true
		});
		watch(typedForm, (newValue) => {
			if (!rememberKey) return;
			const storedData = router.restore(rememberKey);
			const newData = cloneDeep$1(newValue.__remember());
			if (!isEqual(storedData, newData)) router.remember(newData, rememberKey);
		}, {
			immediate: true,
			deep: true
		});
		if (precognitionEndpoint) typedForm.withPrecognition(precognitionEndpoint);
		return {
			form: typedForm,
			setDefaults: (newDefaults) => {
				defaults = newDefaults;
			},
			getTransform: () => transform,
			getPrecognitionEndpoint: () => precognitionEndpoint ?? null,
			markAsSuccessful: () => {
				typedForm.clearErrors();
				typedForm.wasSuccessful = true;
				typedForm.recentlySuccessful = true;
				recentlySuccessfulTimeoutId = setTimeout(() => typedForm.recentlySuccessful = false, config.get("form.recentlySuccessfulDuration"));
			},
			wasDefaultsCalledInOnSuccess: () => defaultsCalledInOnSuccess,
			resetDefaultsCalledInOnSuccess: () => {
				defaultsCalledInOnSuccess = false;
			},
			setRememberExcludeKeys: (keys) => {
				rememberExcludeKeys = keys;
			},
			resetBeforeSubmit: () => {
				typedForm.wasSuccessful = false;
				typedForm.recentlySuccessful = false;
				clearTimeout(recentlySuccessfulTimeoutId);
			},
			finishProcessing: () => {
				typedForm.processing = false;
				typedForm.progress = null;
			},
			withAllErrors: {
				enabled: withAllErrorsEnabled,
				enable: () => {
					withAllErrors = true;
				}
			}
		};
	}
	var reservedFormKeys = null;
	var bootstrapping = false;
	function validateFormDataKeys(data) {
		if (bootstrapping) return;
		if (reservedFormKeys === null) {
			bootstrapping = true;
			reservedFormKeys = new Set(Object.keys(useForm({})));
			bootstrapping = false;
		}
		const conflicts = Object.keys(data).filter((key2) => reservedFormKeys.has(key2));
		if (conflicts.length > 0) console.error(`[Inertia] useForm() data contains field(s) that conflict with form properties: ${conflicts.map((k) => `"${k}"`).join(", ")}. These fields will be overwritten by form methods/properties. Please rename these fields.`);
	}
	function useForm(...args) {
		const { rememberKey, data, precognitionEndpoint } = UseFormUtils.parseUseFormArguments(...args);
		validateFormDataKeys(typeof data === "function" ? cloneDeep$1(data()) : cloneDeep$1(data));
		let cancelToken = null;
		let pendingOptimisticCallback = null;
		const { form: baseForm, setDefaults, getTransform, getPrecognitionEndpoint, markAsSuccessful, wasDefaultsCalledInOnSuccess, resetDefaultsCalledInOnSuccess, setRememberExcludeKeys, resetBeforeSubmit, finishProcessing } = useFormState({
			data,
			rememberKey,
			precognitionEndpoint
		});
		const form = baseForm;
		const createSubmitMethod = (method) => (url, options = {}) => {
			form.submit(method, url, options);
		};
		Object.assign(form, {
			submit(...args2) {
				const { method, url, options } = UseFormUtils.parseSubmitArguments(args2, getPrecognitionEndpoint());
				resetDefaultsCalledInOnSuccess();
				const _options = {
					...options,
					onCancelToken: (token) => {
						cancelToken = token;
						return options.onCancelToken?.(token);
					},
					onBefore: (visit) => {
						resetBeforeSubmit();
						return options.onBefore?.(visit);
					},
					onStart: (visit) => {
						form.processing = true;
						return options.onStart?.(visit);
					},
					onProgress: (event) => {
						form.progress = event ?? null;
						return options.onProgress?.(event);
					},
					onSuccess: async (page2) => {
						markAsSuccessful();
						const onSuccess = options.onSuccess ? await options.onSuccess(page2) : null;
						if (!wasDefaultsCalledInOnSuccess()) {
							setDefaults(cloneDeep$1(form.data()));
							form.isDirty = false;
						}
						return onSuccess;
					},
					onError: (errors) => {
						form.clearErrors().setError(errors);
						return options.onError?.(errors);
					},
					onCancel: () => {
						return options.onCancel?.();
					},
					onFinish: (visit) => {
						finishProcessing();
						cancelToken = null;
						return options.onFinish?.(visit);
					}
				};
				_options.optimistic = _options.optimistic ?? pendingOptimisticCallback ?? void 0;
				pendingOptimisticCallback = null;
				const transformedData = getTransform()(form.data());
				if (method === "delete") router.delete(url, {
					..._options,
					data: transformedData
				});
				else router[method](url, transformedData, _options);
			},
			get: createSubmitMethod("get"),
			post: createSubmitMethod("post"),
			put: createSubmitMethod("put"),
			patch: createSubmitMethod("patch"),
			delete: createSubmitMethod("delete"),
			query: createSubmitMethod("query"),
			cancel() {
				if (cancelToken) cancelToken.cancel();
			},
			dontRemember(...keys) {
				setRememberExcludeKeys(keys);
				return form;
			},
			optimistic(callback) {
				pendingOptimisticCallback = callback;
				return form;
			}
		});
		return getPrecognitionEndpoint() ? form : form;
	}
	function isComponent(value) {
		if (!value) return false;
		if (typeof value === "function") return true;
		if (typeof value === "object") {
			const obj = value;
			return typeof obj.render === "function" || typeof obj.setup === "function" || typeof obj.template === "string" || "__file" in obj || "__name" in obj;
		}
		return false;
	}
	function isRenderFunction(value) {
		if (typeof value !== "function") return false;
		const fn = value;
		return fn.length === 2 && typeof fn.prototype === "undefined";
	}
	var component = /* @__PURE__ */ ref(void 0);
	var page = /* @__PURE__ */ ref();
	var layout = /* @__PURE__ */ shallowRef(null);
	var key = /* @__PURE__ */ ref(void 0);
	var headManager;
	var app_default = /* @__PURE__ */ defineComponent({
		name: "Inertia",
		props: {
			initialPage: {
				type: Object,
				required: true
			},
			initialComponent: {
				type: Object,
				required: false
			},
			resolveComponent: {
				type: Function,
				required: false
			},
			titleCallback: {
				type: Function,
				required: false,
				default: (title) => title
			},
			onHeadUpdate: {
				type: Function,
				required: false,
				default: () => () => {}
			},
			defaultLayout: {
				type: Function,
				required: false
			},
			serverHead: {
				type: [
					Boolean,
					String,
					Function
				],
				required: false
			},
			serverRendered: {
				type: Boolean,
				required: false,
				default: true
			}
		},
		setup({ initialPage, initialComponent, resolveComponent, titleCallback, onHeadUpdate, defaultLayout, serverHead, serverRendered }) {
			component.value = initialComponent ? markRaw(initialComponent) : void 0;
			page.value = {
				...initialPage,
				flash: initialPage.flash ?? {}
			};
			key.value = void 0;
			const isServer = typeof window === "undefined";
			headManager = createHeadManager(isServer, (title) => titleCallback ? titleCallback(title, page.value) : title, onHeadUpdate || (() => {}), resolveServerHead(initialPage, serverHead));
			const hydrated = /* @__PURE__ */ ref(!serverRendered);
			provideHydrationContext(hydrated);
			if (!isServer) {
				onMounted(() => hydrated.value = true);
				router.init({
					initialPage,
					resolveComponent,
					swapComponent: async (options) => {
						if (!options.preserveState) resetLayoutProps();
						component.value = markRaw(options.component);
						page.value = options.page;
						key.value = options.preserveState ? key.value : Date.now();
					},
					onFlash: (flash) => {
						page.value = {
							...page.value,
							flash
						};
					}
				});
				const syncServerHead = (event) => {
					headManager.updateServerHead(resolveServerHead(event.detail.page, serverHead));
				};
				router.on("navigate", syncServerHead);
				router.on("clientVisit", syncServerHead);
			}
			return () => {
				if (component.value) {
					component.value.inheritAttrs = !!component.value.inheritAttrs;
					const child = h(component.value, {
						...page.value.props,
						key: key.value
					});
					if (layout.value) {
						component.value.layout = layout.value;
						layout.value = null;
					}
					if (component.value.layout && isRenderFunction(component.value.layout)) return component.value.layout(h, child);
					let effectiveLayout;
					let callbackProps = null;
					const layoutValue = component.value.layout;
					if (typeof layoutValue === "function" && layoutValue.length <= 1 && typeof layoutValue.prototype === "undefined") {
						const result = layoutValue(page.value.props);
						if (isPropsObjectOrCallback(result, isComponent)) {
							effectiveLayout = defaultLayout?.(page.value.component, page.value);
							callbackProps = result;
						} else effectiveLayout = result;
					} else if (isPropsObject(layoutValue, isComponent)) {
						effectiveLayout = defaultLayout?.(page.value.component, page.value);
						callbackProps = layoutValue;
					} else effectiveLayout = layoutValue ?? defaultLayout?.(page.value.component, page.value);
					if (effectiveLayout) {
						let layouts = normalizeLayouts(effectiveLayout, isComponent, component.value.layout && !callbackProps ? isRenderFunction : void 0);
						if (callbackProps) layouts = layouts.map((l) => ({
							...l,
							props: {
								...l.props,
								...callbackProps
							}
						}));
						if (layouts.length > 0) {
							const dynamicProps = isServer ? {
								shared: {},
								named: {}
							} : state.value;
							return layouts.reduceRight((childNode, layout2) => {
								const layoutComponent = layout2.component;
								layoutComponent.inheritAttrs = !!layoutComponent.inheritAttrs;
								return h(layoutComponent, {
									...page.value.props,
									...layout2.props,
									...dynamicProps.shared,
									...layout2.name ? dynamicProps.named[layout2.name] || {} : {}
								}, () => childNode);
							}, child);
						}
					}
					return child;
				}
			};
		}
	});
	var plugin = { install(app) {
		router.form = useForm;
		Object.defineProperty(app.config.globalProperties, "$inertia", { get: () => router });
		Object.defineProperty(app.config.globalProperties, "$page", { get: () => page.value });
		Object.defineProperty(app.config.globalProperties, "$headManager", { get: () => headManager });
		app.mixin(remember_default);
	} };
	async function createInertiaApp({ id = "app", resolve, setup, title, progress: progress2 = {}, page: page2, render, defaults = {}, nonce, http: http3, live, layout: layout2, serverHead, withApp, dev = false } = {}) {
		config.replace(defaults);
		if (nonce) config.set("nonce", nonce);
		if (http3) http.setClient(http3);
		if (live) configureLive(live);
		if (dev) exposeInterceptors();
		const isServer = typeof window === "undefined";
		const resolveComponent = (name, page3) => Promise.resolve(resolve(name, page3)).then((module) => module.default || module);
		if (isServer && !page2 && !render) return async (page3, renderToString) => {
			let head2 = [];
			const props = {
				initialPage: page3,
				initialComponent: await resolveComponent(page3.component, page3),
				resolveComponent,
				titleCallback: title,
				onHeadUpdate: (elements) => head2 = elements,
				defaultLayout: layout2,
				serverHead,
				serverRendered: true
			};
			let vueApp2;
			if (setup) vueApp2 = setup({
				el: null,
				App: app_default,
				props,
				plugin
			});
			else {
				vueApp2 = createSSRApp({ render: () => h(app_default, props) });
				vueApp2.use(plugin);
				if (withApp) withApp(vueApp2, {
					ssr: true,
					page: page3
				});
			}
			const body = buildSSRBody(id, page3, await renderToString(vueApp2));
			return {
				head: head2,
				body
			};
		};
		const initialPage = page2 || getInitialPageFromDOM(id);
		let head = [];
		const vueApp = await Promise.all([resolveComponent(initialPage.component, initialPage), router.decryptHistory().catch(() => {})]).then(([initialComponent]) => {
			const el = isServer ? null : document.getElementById(id);
			const props = {
				initialPage,
				initialComponent,
				resolveComponent,
				titleCallback: title,
				onHeadUpdate: isServer ? (elements) => head = elements : void 0,
				defaultLayout: layout2,
				serverHead,
				serverRendered: isServer || el.hasAttribute("data-server-rendered")
			};
			if (isServer) return setup({
				el: null,
				App: app_default,
				props,
				plugin
			});
			const target = el;
			const isServerRendered = props.serverRendered;
			if (setup) return setup({
				el: target,
				App: app_default,
				props,
				plugin
			});
			if (isServerRendered) {
				const app = createSSRApp({ render: () => h(app_default, props) });
				app.use(plugin);
				if (withApp) withApp(app, {
					ssr: false,
					page: initialPage
				});
				app.mount(target);
			} else {
				const app = createApp({ render: () => h(app_default, props) });
				app.use(plugin);
				if (withApp) withApp(app, {
					ssr: false,
					page: initialPage
				});
				app.mount(target);
			}
		});
		if (!isServer && progress2) setupProgress(progress2);
		if (isServer && render && vueApp) {
			const body = buildSSRBody(id, initialPage, await render(vueApp));
			return {
				head,
				body
			};
		}
	}
	var config = config$1.extend({});
	// src/embedded.js
	var pages = /* #__PURE__ */ Object.assign({
		"./pages/Home.vue": Home_exports,
		"./pages/Todos/Index.vue": Index_exports
	});
	var render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.vue`] });
	globalThis.renderInertiaPage = async (json) => JSON.stringify(await (await render)(JSON.parse(json), renderToString));
	globalThis.renderInertiaPageRaw = async (json) => {
		const { head, body } = await (await render)(JSON.parse(json), renderToString);
		return head.join("\n") + "\n<!--inertia-body-->\n" + body;
	};
})();
