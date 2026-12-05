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
	// node_modules/svelte/src/constants.js
	var UNINITIALIZED = Symbol("uninitialized");
	// node_modules/svelte/src/escaping.js
	var ATTR_REGEX = /[&"<]/g;
	var CONTENT_REGEX = /[&<]/g;
	/**
	* @template V
	* @param {V} value
	* @param {boolean} [is_attr]
	*/
	function escape_html(value, is_attr) {
		const str = String(value ?? "");
		const pattern = is_attr ? ATTR_REGEX : CONTENT_REGEX;
		pattern.lastIndex = 0;
		let escaped = "";
		let last = 0;
		while (pattern.test(str)) {
			const i = pattern.lastIndex - 1;
			const ch = str[i];
			escaped += str.substring(last, i) + (ch === "&" ? "&amp;" : ch === "\"" ? "&quot;" : "&lt;");
			last = i + 1;
		}
		return escaped + str.substring(last);
	}
	// node_modules/clsx/dist/clsx.mjs
	function r(e) {
		var t, f, n = "";
		if ("string" == typeof e || "number" == typeof e) n += e;
		else if ("object" == typeof e) if (Array.isArray(e)) {
			var o = e.length;
			for (t = 0; t < o; t++) e[t] && (f = r(e[t])) && (n && (n += " "), n += f);
		} else for (f in e) e[f] && (n && (n += " "), n += f);
		return n;
	}
	function clsx$1() {
		for (var e, t, f = 0, n = "", o = arguments.length; f < o; f++) (e = arguments[f]) && (t = r(e)) && (n && (n += " "), n += t);
		return n;
	}
	// node_modules/svelte/src/internal/shared/utils.js
	var is_array = Array.isArray;
	Array.prototype.indexOf;
	Array.prototype.includes;
	Array.from;
	Array.prototype;
	var has_own_property = Object.prototype.hasOwnProperty;
	var noop$2 = () => {};
	/**
	* `array.push(...items)` overflows the stack for large `items`.
	* @template T
	* @param {T[]} array
	* @param {T[]} items
	*/
	function push_array(array, items) {
		for (var i = 0; i < items.length; i++) array.push(items[i]);
	}
	/**
	* TODO replace with Promise.withResolvers once supported widely enough
	* @template [T=void]
	*/
	function deferred() {
		/** @type {(value: T) => void} */
		var resolve;
		/** @type {(reason: any) => void} */
		var reject;
		return {
			promise: new Promise((res, rej) => {
				resolve = res;
				reject = rej;
			}),
			resolve,
			reject
		};
	}
	// node_modules/svelte/src/internal/shared/attributes.js
	/**
	* `<div translate={false}>` should be rendered as `<div translate="no">` and _not_
	* `<div translate="false">`, which is equivalent to `<div translate="yes">`. There
	* may be other odd cases that need to be added to this list in future
	* @type {Record<string, Map<any, string>>}
	*/
	var replacements = { translate: /* @__PURE__ */ new Map([[true, "yes"], [false, "no"]]) };
	/**
	* @template V
	* @param {string} name
	* @param {V} value
	* @param {boolean} [is_boolean]
	* @returns {string}
	*/
	function attr(name, value, is_boolean = false) {
		if (name === "hidden" && value !== "until-found") is_boolean = true;
		if (value == null || is_boolean && !value && value !== "") return "";
		const normalized = has_own_property.call(replacements, name) && replacements[name].get(value) || value;
		return ` ${name}${is_boolean ? `=""` : `="${escape_html(normalized, true)}"`}`;
	}
	/**
	* Small wrapper around clsx to preserve Svelte's (weird) handling of falsy values.
	* TODO Svelte 6 revisit this, and likely turn all falsy values into the empty string (what clsx also does)
	* @param  {any} value
	*/
	function clsx(value) {
		if (typeof value === "object") return clsx$1(value);
		else return value ?? "";
	}
	var whitespace = [..." 	\n\r\f\xA0\v﻿"];
	/**
	* @param {any} value
	* @param {string | null} [hash]
	* @param {Record<string, boolean>} [directives]
	* @returns {string | null}
	*/
	function to_class(value, hash, directives) {
		var classname = value == null ? "" : "" + value;
		if (hash) classname = classname ? classname + " " + hash : hash;
		if (directives) {
			for (var key of Object.keys(directives)) if (directives[key]) classname = classname ? classname + " " + key : key;
			else if (classname.length) {
				var len = key.length;
				var a = 0;
				while ((a = classname.indexOf(key, a)) >= 0) {
					var b = a + len;
					if ((a === 0 || whitespace.includes(classname[a - 1])) && (b === classname.length || whitespace.includes(classname[b]))) classname = (a === 0 ? "" : classname.substring(0, a)) + classname.substring(b + 1);
					else a = b;
				}
			}
		}
		return classname === "" ? null : classname;
	}
	/**
	*
	* @param {Record<string,any>} styles
	* @param {boolean} important
	*/
	function append_styles(styles, important = false) {
		var separator = important ? " !important;" : ";";
		var css = "";
		for (var key of Object.keys(styles)) {
			var value = styles[key];
			if (value != null && value !== "") css += " " + key + ": " + value + separator;
		}
		return css;
	}
	/**
	* @param {string} name
	* @returns {string}
	*/
	function to_css_name(name) {
		if (name[0] !== "-" || name[1] !== "-") return name.toLowerCase();
		return name;
	}
	/**
	* @param {any} value
	* @param {Record<string, any> | [Record<string, any>, Record<string, any>]} [styles]
	* @returns {string | null}
	*/
	function to_style(value, styles) {
		if (styles) {
			var new_style = "";
			/** @type {Record<string,any> | undefined} */
			var normal_styles;
			/** @type {Record<string,any> | undefined} */
			var important_styles;
			if (Array.isArray(styles)) {
				normal_styles = styles[0];
				important_styles = styles[1];
			} else normal_styles = styles;
			if (value) {
				value = String(value).replaceAll(/\/\*.*?\*\//g, "").trim();
				/** @type {boolean | '"' | "'"} */
				var in_str = false;
				var in_apo = 0;
				var in_comment = false;
				var reserved_names = [];
				if (normal_styles) reserved_names.push(...Object.keys(normal_styles).map(to_css_name));
				if (important_styles) reserved_names.push(...Object.keys(important_styles).map(to_css_name));
				var start_index = 0;
				var name_index = -1;
				const len = value.length;
				for (var i = 0; i < len; i++) {
					var c = value[i];
					if (in_comment) {
						if (c === "/" && value[i - 1] === "*") in_comment = false;
					} else if (in_str) {
						if (in_str === c) in_str = false;
					} else if (c === "/" && value[i + 1] === "*") in_comment = true;
					else if (c === "\"" || c === "'") in_str = c;
					else if (c === "(") in_apo++;
					else if (c === ")") in_apo--;
					if (!in_comment && in_str === false && in_apo === 0) {
						if (c === ":" && name_index === -1) name_index = i;
						else if (c === ";" || i === len - 1) {
							if (name_index !== -1) {
								var name = to_css_name(value.substring(start_index, name_index).trim());
								if (!reserved_names.includes(name)) {
									if (c !== ";") i++;
									var property = value.substring(start_index, i).trim();
									new_style += " " + property + ";";
								}
							}
							start_index = i + 1;
							name_index = -1;
						}
					}
				}
			}
			if (normal_styles) new_style += append_styles(normal_styles);
			if (important_styles) new_style += append_styles(important_styles, true);
			new_style = new_style.trim();
			return new_style === "" ? null : new_style;
		}
		return value == null ? null : String(value);
	}
	// node_modules/svelte/src/internal/client/constants.js
	/** allow users to ignore aborted signal errors if `reason.name === 'StaleReactionError` */
	var STALE_REACTION = new class StaleReactionError extends Error {
		name = "StaleReactionError";
		message = "The reaction that called `getAbortSignal()` was re-run or destroyed";
	}();
	globalThis.document?.contentType;
	// node_modules/svelte/src/internal/shared/errors.js
	/**
	* `%name%(...)` can only be used during component initialisation
	* @param {string} name
	* @returns {never}
	*/
	function lifecycle_outside_component(name) {
		throw new Error(`https://svelte.dev/e/lifecycle_outside_component`);
	}
	/**
	* Context was not set in the current component or any of its ancestors
	* @returns {never}
	*/
	function missing_context() {
		throw new Error(`https://svelte.dev/e/missing_context`);
	}
	/**
	* `setContext` must be called when a component first initializes, not in a subsequent effect or after an `await` expression
	* @returns {never}
	*/
	function set_context_after_init() {
		throw new Error(`https://svelte.dev/e/set_context_after_init`);
	}
	// node_modules/svelte/src/internal/flags/index.js
	/** True if experimental.async=true */
	var async_mode_flag = false;
	// node_modules/svelte/src/internal/shared/context.js
	/**
	* @template T
	* @param {(key: object) => T} get_context
	* @param {(key: object, context: T) => T} set_context
	* @param {(key: object) => boolean} has_context
	* @returns {[() => T, (context: T) => T, () => boolean]}
	*/
	function create_context(get_context, set_context, has_context) {
		const key = {};
		return [
			() => {
				if (!has_context(key)) missing_context();
				return get_context(key);
			},
			(context) => set_context(key, context),
			() => has_context(key)
		];
	}
	/**
	* @typedef {{ p: Context | null, c: Map<unknown, unknown> | null }} Context
	*/
	/**
	* @param {Context} context
	* @returns {Map<unknown, unknown> | null}
	*/
	function get_parent_context(context) {
		let parent = context.p;
		while (parent !== null && parent.c === null) parent = parent.p;
		return parent?.c ?? null;
	}
	/**
	* @param {Context | null} context
	* @param {string} name
	* @returns {Map<unknown, unknown>}
	*/
	function get_or_init_context_map(context, name) {
		if (context === null) lifecycle_outside_component(name);
		return context.c ??= new Map(get_parent_context(context) || void 0);
	}
	// node_modules/svelte/src/internal/server/hydration.js
	var BLOCK_OPEN = `<!--[-->`;
	var BLOCK_CLOSE = `<!--]-->`;
	var EMPTY_COMMENT = `<!---->`;
	// node_modules/svelte/src/utils.js
	/**
	* Attributes that are boolean, i.e. they are present or not present.
	*/
	var DOM_BOOLEAN_ATTRIBUTES = [
		"allowfullscreen",
		"async",
		"autofocus",
		"autoplay",
		"checked",
		"controls",
		"default",
		"disabled",
		"formnovalidate",
		"indeterminate",
		"inert",
		"ismap",
		"loop",
		"multiple",
		"muted",
		"nomodule",
		"novalidate",
		"open",
		"playsinline",
		"readonly",
		"required",
		"reversed",
		"seamless",
		"selected",
		"webkitdirectory",
		"defer",
		"disablepictureinpicture",
		"disableremoteplayback"
	];
	/**
	* Returns `true` if `name` is a boolean attribute
	* @param {string} name
	*/
	function is_boolean_attribute(name) {
		return DOM_BOOLEAN_ATTRIBUTES.includes(name);
	}
	[...DOM_BOOLEAN_ATTRIBUTES];
	// node_modules/svelte/src/internal/server/errors.js
	/**
	* The node API `AsyncLocalStorage` is not available, but is required to use async server rendering.
	* @returns {never}
	*/
	function async_local_storage_unavailable() {
		const error = /* @__PURE__ */ new Error(`async_local_storage_unavailable\nThe node API \`AsyncLocalStorage\` is not available, but is required to use async server rendering.\nhttps://svelte.dev/e/async_local_storage_unavailable`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* Encountered asynchronous work while rendering synchronously.
	* @returns {never}
	*/
	function await_invalid() {
		const error = /* @__PURE__ */ new Error(`await_invalid\nEncountered asynchronous work while rendering synchronously.\nhttps://svelte.dev/e/await_invalid`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* The `html` property of server render results has been deprecated. Use `body` instead.
	* @returns {never}
	*/
	function html_deprecated() {
		const error = /* @__PURE__ */ new Error(`html_deprecated\nThe \`html\` property of server render results has been deprecated. Use \`body\` instead.\nhttps://svelte.dev/e/html_deprecated`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* `csp.nonce` was set while `csp.hash` was `true`. These options cannot be used simultaneously.
	* @returns {never}
	*/
	function invalid_csp() {
		const error = /* @__PURE__ */ new Error(`invalid_csp\n\`csp.nonce\` was set while \`csp.hash\` was \`true\`. These options cannot be used simultaneously.\nhttps://svelte.dev/e/invalid_csp`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* The `idPrefix` option cannot include `--`.
	* @returns {never}
	*/
	function invalid_id_prefix() {
		const error = /* @__PURE__ */ new Error(`invalid_id_prefix\nThe \`idPrefix\` option cannot include \`--\`.\nhttps://svelte.dev/e/invalid_id_prefix`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* `%name%(...)` is not available on the server
	* @param {string} name
	* @returns {never}
	*/
	function lifecycle_function_unavailable(name) {
		const error = /* @__PURE__ */ new Error(`lifecycle_function_unavailable\n\`${name}(...)\` is not available on the server\nhttps://svelte.dev/e/lifecycle_function_unavailable`);
		error.name = "Svelte error";
		throw error;
	}
	/**
	* Could not resolve `render` context.
	* @returns {never}
	*/
	function server_context_required() {
		const error = /* @__PURE__ */ new Error(`server_context_required\nCould not resolve \`render\` context.\nhttps://svelte.dev/e/server_context_required`);
		error.name = "Svelte error";
		throw error;
	}
	// node_modules/svelte/src/internal/server/context.js
	/** @import { SSRContext } from '#server' */
	/** @type {SSRContext | null} */
	var ssr_context = null;
	/** @param {SSRContext | null} v */
	function set_ssr_context(v) {
		ssr_context = v;
	}
	/**
	* @template T
	* @returns {[() => T, (context: T) => T, () => boolean]}
	* @since 5.40.0
	*/
	function createContext() {
		return create_context(getContext, setContext, hasContext);
	}
	/**
	* @template T
	* @param {any} key
	* @returns {T}
	*/
	function getContext(key) {
		return get_or_init_context_map(ssr_context, "getContext").get(key);
	}
	/**
	* @template T
	* @param {any} key
	* @param {T} context
	* @returns {T}
	*/
	function setContext(key, context) {
		const context_map = get_or_init_context_map(ssr_context, "setContext");
		if (ssr_context.i) set_context_after_init();
		context_map.set(key, context);
		return context;
	}
	/**
	* @param {any} key
	* @returns {boolean}
	*/
	function hasContext(key) {
		return get_or_init_context_map(ssr_context, "hasContext").has(key);
	}
	/**
	* @param {Function} [fn]
	*/
	function push(fn) {
		ssr_context = {
			p: ssr_context,
			c: null,
			r: null,
			i: false
		};
	}
	function pop() {
		ssr_context = ssr_context.p;
	}
	/**
	* A `hydratable` value with key `%key%` was created, but at least part of it was not used during the render.
	* 
	* The `hydratable` was initialized in:
	* %stack%
	* @param {string} key
	* @param {string} stack
	*/
	function unresolved_hydratable(key, stack) {
		console.warn(`https://svelte.dev/e/unresolved_hydratable`);
	}
	// node_modules/svelte/src/internal/server/render-context.js
	/** @import { AsyncLocalStorage } from 'node:async_hooks' */
	/** @import { RenderContext } from '#server' */
	/** @type {Promise<void> | null} */
	var current_render = null;
	/** @type {RenderContext | null} */
	var context = null;
	/** @returns {RenderContext} */
	function get_render_context() {
		const store = context ?? als?.getStore();
		if (!store) server_context_required();
		return store;
	}
	/**
	* @template T
	* @param {() => Promise<T>} fn
	* @returns {Promise<T>}
	*/
	async function with_render_context(fn) {
		context = { hydratable: {
			lookup: /* @__PURE__ */ new Map(),
			comparisons: [],
			unresolved_promises: /* @__PURE__ */ new Map()
		} };
		if (in_webcontainer()) {
			const { promise, resolve } = deferred();
			const previous_render = current_render;
			current_render = promise;
			await previous_render;
			return fn().finally(resolve);
		}
		try {
			if (als === null) async_local_storage_unavailable();
			return als.run(context, fn);
		} finally {
			context = null;
		}
	}
	/** @type {AsyncLocalStorage<RenderContext | null> | null} */
	var als = null;
	/** @type {Promise<void> | null} */
	var als_import = null;
	/**
	*
	* @returns {Promise<void>}
	*/
	function init_render_context() {
		als_import ??= import("node:async_hooks").then((hooks) => {
			als = new hooks.AsyncLocalStorage();
		}).then(noop$2, noop$2);
		return als_import;
	}
	function in_webcontainer() {
		return !!globalThis.process?.versions?.webcontainer;
	}
	// node_modules/svelte/src/internal/server/crypto.js
	var text_encoder;
	var crypto;
	/** @param {string} module_name */
	var obfuscated_import = (module_name) => import(
		/* @vite-ignore */
		module_name
);
	/** @param {string} data */
	async function sha256(data) {
		text_encoder ??= new TextEncoder();
		crypto ??= globalThis.crypto?.subtle?.digest ? globalThis.crypto : (await obfuscated_import("node:crypto")).webcrypto;
		return base64_encode(await crypto.subtle.digest("SHA-256", text_encoder.encode(data)));
	}
	/**
	* @param {Uint8Array} bytes
	* @returns {string}
	*/
	function base64_encode(bytes) {
		if (globalThis.Buffer) return globalThis.Buffer.from(bytes).toString("base64");
		let binary = "";
		for (let i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i]);
		return btoa(binary);
	}
	// node_modules/devalue/src/javascript-source.js
	var SOURCE = Symbol("JavaScriptSource");
	var JavaScriptSource = class JavaScriptSource {
		/**
		* @param {TemplateStringsArray} strings
		* @param {unknown[]} values
		*/
		constructor(strings, values) {
			this.strings = strings;
			this.values = values;
		}
		/**
		* @param {(value: unknown) => string} fn
		*/
		render(fn) {
			const { strings, values } = this;
			let result = strings[0];
			for (let i = 0; i < values.length; i++) {
				const value = values[i];
				result += JavaScriptSource.is_fragment(value) ? JavaScriptSource.from(value).render(fn) : fn(value);
				result += strings[i + 1];
			}
			return result;
		}
		/**
		* @param {(value: unknown) => void} fn
		* @param {Set<string>} reserved
		* @param {Set<readonly string[]>} templates
		*/
		visit(fn, reserved, templates) {
			const { strings, values } = this;
			if (!templates.has(strings)) {
				templates.add(strings);
				for (const string of strings) {
					const decoded = string.replace(/\\u(?:([\da-f]{4})|\{([\da-f]+)\})/gi, (escape, hex, code_point) => {
						const code = parseInt(hex || code_point, 16);
						return code < 128 ? String.fromCharCode(code) : escape;
					});
					for (const name of decoded.match(/[a-zA-Z_$][\w$]*/g) || []) reserved.add(name);
				}
			}
			for (const value of values) if (JavaScriptSource.is_fragment(value)) JavaScriptSource.from(value).visit(fn, reserved, templates);
			else fn(value);
		}
		/**
		* @param {unknown} value
		* @returns {value is JavaScriptFragment}
		*/
		static is_fragment(value) {
			return typeof value === "object" && value !== null && SOURCE in value;
		}
		/**
		* @param {JavaScriptFragment} fragment
		* @returns {JavaScriptSource}
		*/
		static from(fragment) {
			if (!JavaScriptSource.is_fragment(fragment)) throw new TypeError("Invalid JavaScript fragment");
			return fragment[SOURCE];
		}
	};
	/**
	* @param {TemplateStringsArray} strings
	* @param {...unknown} values
	* @returns {JavaScriptFragment}
	*/
	function js(strings, ...values) {
		if (!Array.isArray(strings) || !Array.isArray(strings.raw)) throw new TypeError("`js` must be used as a tagged template, but was called as a regular function");
		return { [SOURCE]: new JavaScriptSource(strings, values) };
	}
	var MAX_ARRAY_INDEX = 2 ** 32 - 1 - 1;
	// node_modules/devalue/src/utils.js
	var name_chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ_$";
	var reserved_names = /^(?:do|if|in|for|int|let|new|try|var|byte|case|char|else|enum|goto|long|this|void|with|await|break|catch|class|const|final|float|short|super|throw|while|yield|delete|double|export|import|native|return|switch|throws|typeof|boolean|default|extends|finally|package|private|abstract|continue|debugger|function|volatile|interface|protected|transient|implements|instanceof|synchronized)$/;
	/** @type {Record<string, string>} */
	var escaped = {
		"<": "\\u003C",
		"\\": "\\\\",
		"\b": "\\b",
		"\f": "\\f",
		"\n": "\\n",
		"\r": "\\r",
		"	": "\\t",
		"\u2028": "\\u2028",
		"\u2029": "\\u2029"
	};
	var DevalueError = class extends Error {
		/**
		* @param {string} message
		* @param {string[]} keys
		* @param {any} [value] - The value that failed to be serialized
		* @param {any} [root] - The root value being serialized
		*/
		constructor(message, keys, value, root) {
			super(message);
			this.name = "DevalueError";
			this.path = keys.join("");
			this.value = value;
			this.root = root;
		}
	};
	/**
	* Marks a Map key on the path being serialized. The key itself is recorded
	* right after the marker, so nothing is formatted or allocated per entry.
	*/
	var MAP_KEY = Symbol();
	/**
	* Formats the path recorded on the way to the value being serialized — a
	* property key, an array index, or `MAP_KEY` followed by a Map key — into
	* the segments a `DevalueError` joins. Only runs when an error is raised.
	* @param {any[]} keys
	* @param {(key: any) => string} format_map_key
	* @returns {string[]}
	*/
	function format_path(keys, format_map_key) {
		/** @type {string[]} */
		const path = [];
		for (let i = 0; i < keys.length; i += 1) {
			const segment = keys[i];
			if (segment === MAP_KEY) path.push(`.get(${format_map_key(keys[++i])})`);
			else if (typeof segment === "number") path.push(`[${segment}]`);
			else path.push(stringify_key(segment));
		}
		return path;
	}
	/** @param {any} thing */
	function is_primitive(thing) {
		return thing === null || typeof thing !== "object" && typeof thing !== "function";
	}
	var object_proto_names = /* @__PURE__ */ Object.getOwnPropertyNames(Object.prototype).sort().join("\0");
	/** @param {any} thing */
	function is_plain_object(thing) {
		const proto = Object.getPrototypeOf(thing);
		return proto === Object.prototype || proto === null || Object.getPrototypeOf(proto) === null || Object.getOwnPropertyNames(proto).sort().join("\0") === object_proto_names;
	}
	/** @param {any} thing */
	function get_type(thing) {
		return Object.prototype.toString.call(thing).slice(8, -1);
	}
	/** @param {any} thing */
	function is_buffer(thing) {
		return typeof Buffer !== "undefined" && Buffer.isBuffer(thing);
	}
	/**
	* Emit an array whose storage is not proportional to its declared length.
	* Touching and deleting the largest valid index forces dictionary elements
	* before setting the length; assigning .length on [] can still eagerly allocate.
	* @param {number} length
	*/
	function stringify_sparse_array(length) {
		return `(function(a){a[${MAX_ARRAY_INDEX}]=0;delete a[${MAX_ARRAY_INDEX}];a.length=${length};return a}([]))`;
	}
	/** Returns the compact JavaScript identifier at `index`. @param {number} index */
	function get_name(index) {
		let name = "";
		do {
			name = name_chars[index % 54] + name;
			index = ~~(index / 54) - 1;
		} while (index >= 0);
		return reserved_names.test(name) ? `${name}0` : name;
	}
	var needs_escape = /["<\\\u0000-\u001f\u2028\u2029]/;
	var surrogate = /[\ud800-\udfff]/;
	/** @type {(str: string) => boolean} */
	var is_well_formed = typeof String.prototype.isWellFormed === "function" ? (str) => str.isWellFormed() : (str) => !surrogate.test(str);
	var json_leaves_raw = /[<\u2028\u2029]/g;
	/** @type {Record<string, string>} */
	var raw_escapes = {
		"<": "\\u003C",
		"\u2028": "\\u2028",
		"\u2029": "\\u2029"
	};
	/** @param {string} char */
	function escape_raw(char) {
		return raw_escapes[char];
	}
	/** @param {string} str */
	function stringify_string(str) {
		if (!needs_escape.test(str) && is_well_formed(str)) return `"${str}"`;
		return JSON.stringify(str).replace(json_leaves_raw, escape_raw);
	}
	/** @param {Record<string | symbol, any>} object */
	function enumerable_symbols(object) {
		const symbols = Object.getOwnPropertySymbols(object);
		return symbols.length === 0 ? symbols : symbols.filter((symbol) => Object.getOwnPropertyDescriptor(object, symbol)?.enumerable);
	}
	var is_identifier = /^[a-zA-Z_$][a-zA-Z_$0-9]*$/;
	/** @param {string} key */
	function stringify_key(key) {
		return is_identifier.test(key) ? "." + key : "[" + JSON.stringify(key) + "]";
	}
	/** @param {number} n */
	function is_valid_array_index(n) {
		if (!Number.isInteger(n)) return false;
		if (n < 0) return false;
		if (n > MAX_ARRAY_INDEX) return false;
		return true;
	}
	/** @param {string} s */
	function is_valid_array_index_string(s) {
		if (s.length === 0) return false;
		if (s.length > 1 && s.charCodeAt(0) === 48) return false;
		for (let i = 0; i < s.length; i++) {
			const c = s.charCodeAt(i);
			if (c < 48 || c > 57) return false;
		}
		return is_valid_array_index(+s);
	}
	/**
	* Returns the length of the leading run of valid array indices in `keys`.
	* @param {readonly string[]} keys
	*/
	function array_index_cut(keys) {
		for (var i = keys.length - 1; i >= 0; i--) if (is_valid_array_index_string(keys[i])) break;
		return i + 1;
	}
	/**
	* Finds the populated indices of an array.
	* @param {unknown[]} array
	*/
	function valid_array_indices(array) {
		const keys = Object.keys(array);
		keys.length = array_index_cut(keys);
		return keys;
	}
	// node_modules/devalue/src/uneval.js
	/**
	* @import { UnevalReplacer } from './types.js';
	*/
	var unsafe_chars = /[<\b\f\n\r\t\0\u2028\u2029]/g;
	var MIN_STRING_LENGTH = 128;
	/**
	* Turn a value into the JavaScript that creates an equivalent value
	* @param {any} value
	* @param {UnevalReplacer} [replacer]
	*/
	function uneval(value, replacer) {
		/** @type {Map<any, string>} */
		const names = /* @__PURE__ */ new Map();
		const reserved = /* @__PURE__ */ new Set();
		const templates = /* @__PURE__ */ new Set();
		const seen = /* @__PURE__ */ new Set();
		/** @type {any[]} */
		const keys = [];
		/** @type {Map<any, JavaScriptSource>} */
		const custom = /* @__PURE__ */ new Map();
		/**
		* @param {string} message
		* @param {any} thing
		* @returns {never}
		*/
		function error(message, thing) {
			throw new DevalueError(message, format_path(keys, (key) => is_primitive(key) ? stringify_primitive(key) : "..."), thing, value);
		}
		/** @type {Map<string | bigint, number> | undefined} */
		let primitive_counts;
		/** @type {Map<string | bigint, string> | undefined} */
		let primitives;
		/** @param {any} thing */
		function stringify_cached_primitive(thing) {
			if (typeof thing === "string" && thing.length >= MIN_STRING_LENGTH || typeof thing === "bigint") {
				primitives ??= /* @__PURE__ */ new Map();
				let literal = primitives.get(thing);
				if (literal === void 0) {
					literal = stringify_primitive(thing);
					primitives.set(thing, literal);
				}
				return literal;
			}
			return stringify_primitive(thing);
		}
		/** @param {any} thing */
		function walk(thing) {
			if (!is_primitive(thing)) {
				if (seen.has(thing)) {
					if (!names.has(thing)) names.set(thing, "");
					return;
				}
				seen.add(thing);
				if (replacer) {
					const fragment = replacer(thing, js);
					if (fragment) {
						const source = JavaScriptSource.from(fragment);
						custom.set(thing, source);
						source.visit(walk, reserved, templates);
						return;
					}
					if (fragment !== void 0 && fragment !== null && fragment !== false) throw new TypeError("Invalid uneval replacer result");
				}
				if (typeof thing === "function") error(`Cannot stringify a function`, thing);
				switch (get_type(thing)) {
					case "BigInt":
					case "String":
						walk(thing.valueOf());
						return;
					case "Number":
					case "Boolean":
					case "Date":
					case "RegExp":
					case "URL":
					case "URLSearchParams": return;
					case "Array":
						for (const i of valid_array_indices(thing)) {
							keys.push(+i);
							walk(thing[i]);
							keys.pop();
						}
						break;
					case "Set":
						for (const value of thing) walk(value);
						break;
					case "Map":
						for (const [key, value] of thing) {
							keys.push(MAP_KEY, key);
							walk(key);
							walk(value);
							keys.pop();
							keys.pop();
						}
						break;
					case "Int8Array":
					case "Uint8Array":
					case "Uint8ClampedArray":
					case "Int16Array":
					case "Uint16Array":
					case "Float16Array":
					case "Int32Array":
					case "Uint32Array":
					case "Float32Array":
					case "Float64Array":
					case "BigInt64Array":
					case "BigUint64Array":
					case "DataView":
						if (!is_buffer(thing)) walk(thing.buffer);
						return;
					case "ArrayBuffer": return;
					case "Temporal.Duration":
					case "Temporal.Instant":
					case "Temporal.PlainDate":
					case "Temporal.PlainTime":
					case "Temporal.PlainDateTime":
					case "Temporal.PlainMonthDay":
					case "Temporal.PlainYearMonth":
					case "Temporal.ZonedDateTime": return;
					default:
						if (!is_plain_object(thing)) error(`Cannot stringify arbitrary non-POJOs`, thing);
						if (enumerable_symbols(thing).length > 0) error(`Cannot stringify POJOs with symbolic keys`, thing);
						for (const key of Object.keys(thing)) {
							if (key === "__proto__") error(`Cannot stringify objects with __proto__ keys`, thing);
							keys.push(key);
							walk(thing[key]);
							keys.pop();
						}
				}
			} else if (typeof thing === "symbol") error(`Cannot stringify a Symbol primitive`, thing);
			else if (typeof thing === "string" && thing.length >= MIN_STRING_LENGTH || typeof thing === "bigint") {
				primitive_counts ??= /* @__PURE__ */ new Map();
				primitive_counts.set(thing, (primitive_counts.get(thing) || 0) + 1);
			}
		}
		walk(value);
		let name_index = 0;
		function next_name() {
			let name;
			do
				name = get_name(name_index++);
			while (reserved.has(name));
			return name;
		}
		for (const thing of names.keys()) names.set(thing, next_name());
		if (primitive_counts) for (const [thing, count] of primitive_counts) {
			if (count < 2) continue;
			const name = next_name();
			const length = stringify_cached_primitive(thing).length;
			if (length * count > length + (count + 1) * name.length + 40) names.set(thing, name);
		}
		seen.clear();
		const inlining = custom.size > 0 ? /* @__PURE__ */ new Set() : null;
		/** @type {Map<any, () => void>} */
		const initializers = /* @__PURE__ */ new Map();
		/** @type {string[]} */
		const statements = [];
		/**
		* @param {any} thing
		* @returns {string}
		*/
		function stringify(thing) {
			const name = names.get(thing);
			if (name) {
				if (!seen.has(thing)) {
					if (is_primitive(thing)) {
						seen.add(thing);
						statements.push(`let ${name}=${stringify_cached_primitive(thing)}`);
						return name;
					}
					const type = custom.has(thing) ? null : get_type(thing);
					switch (type) {
						case "Object":
							seen.add(thing);
							statements.push(`let ${name}=${Object.getPrototypeOf(thing) === null ? "Object.create(null)" : "{}"}`);
							Object.keys(thing).forEach((key) => {
								statements.push(`${name}${safe_prop(key)}=${stringify(thing[key])}`);
							});
							break;
						case "Array": {
							seen.add(thing);
							const indices = valid_array_indices(thing);
							const array = thing.length > 32 + 2 * indices.length ? stringify_sparse_array(thing.length) : `Array(${thing.length})`;
							statements.push(`let ${name}=${array}`);
							for (const i of indices) statements.push(`${name}[${i}]=${stringify(thing[i])}`);
							break;
						}
						case "Set":
						case "Map": {
							seen.add(thing);
							/** @type {string[]} */
							const entries = [];
							let initialized = false;
							let statement_index = -1;
							const initialize = () => {
								if (initialized) return;
								initialized = true;
								initializers.delete(thing);
								statements.push(`let ${name}=new ${type}${entries.length ? `([${entries.join(",")}])` : ""}`);
							};
							initializers.set(thing, initialize);
							for (const entry of thing) {
								const args = type === "Map" ? `${stringify(entry[0])},${stringify(entry[1])}` : stringify(entry);
								if (!initialized) entries.push(type === "Map" ? `[${args}]` : args);
								else {
									const call = `.${type === "Map" ? "set" : "add"}(${args})`;
									if (statement_index === statements.length - 1) statements[statement_index] += call;
									else statement_index = statements.push(name + call) - 1;
								}
							}
							initialize();
							break;
						}
						default:
							const str = actually_stringify(thing);
							if (!seen.has(thing)) statements.push(`let ${name}=${str}`);
							seen.add(thing);
					}
				} else initializers.get(thing)?.();
				return name;
			}
			if (is_primitive(thing)) return stringify_cached_primitive(thing);
			if (inlining === null) return actually_stringify(thing);
			if (inlining.has(thing)) {
				names.set(thing, next_name());
				return stringify(thing);
			}
			inlining.add(thing);
			const str = actually_stringify(thing);
			inlining.delete(thing);
			return names.get(thing) || str;
		}
		/**
		* @param {any} thing
		* @returns {string}
		*/
		function actually_stringify(thing) {
			const source = custom.get(thing);
			if (source) return source.render(stringify);
			const type = get_type(thing);
			switch (type) {
				case "Number":
				case "String":
				case "Boolean":
				case "BigInt": return `Object(${stringify(thing.valueOf())})`;
				case "RegExp":
					const { source, flags } = thing;
					return flags ? `new RegExp(${stringify_string(source)},"${flags}")` : `new RegExp(${stringify_string(source)})`;
				case "Date": return `new Date(${thing.getTime()})`;
				case "URL": return `new URL(${stringify_string(thing.toString())})`;
				case "URLSearchParams": return `new URLSearchParams(${stringify_string(thing.toString())})`;
				case "Array": {
					let has_holes = false;
					let result = "[";
					for (let i = 0; i < thing.length; i += 1) {
						if (i > 0) result += ",";
						if (Object.hasOwn(thing, i)) result += stringify(thing[i]);
						else if (!has_holes) {
							const populated_keys = valid_array_indices(thing);
							const population = populated_keys.length;
							const d = String(thing.length).length;
							const array = stringify_sparse_array(thing.length);
							if (thing.length + 2 > array.length + 18 + population * (d + 2)) return `Object.assign(${array},{${populated_keys.map((k) => `${k}:${stringify(thing[k])}`).join(",")}})`;
							has_holes = true;
						}
					}
					const tail = thing.length === 0 || Object.hasOwn(thing, thing.length - 1) ? "" : ",";
					return result + tail + "]";
				}
				case "Set": return `new Set([${Array.from(thing, stringify).join(",")}])`;
				case "Map": return `new Map([${Array.from(thing, ([k, v]) => `[${stringify(k)},${stringify(v)}]`).join(",")}])`;
				case "Int8Array":
				case "Uint8Array":
				case "Uint8ClampedArray":
				case "Int16Array":
				case "Uint16Array":
				case "Float16Array":
				case "Int32Array":
				case "Uint32Array":
				case "Float32Array":
				case "Float64Array":
				case "BigInt64Array":
				case "BigUint64Array": {
					if (is_buffer(thing)) thing = new Uint8Array(thing);
					if (thing.buffer.byteLength % thing.BYTES_PER_ELEMENT !== 0) return `new ${type}(${stringify(thing.buffer)},${thing.byteOffset},${thing.length})`;
					let str = `new ${type}`;
					if (!names.has(thing.buffer)) str += `([${stringify_typed_array_elements(type, thing.buffer)}])`;
					else str += `(${stringify(thing.buffer)})`;
					if (thing.byteLength !== thing.buffer.byteLength) {
						const start = thing.byteOffset / thing.BYTES_PER_ELEMENT;
						const end = start + thing.length;
						str += `.subarray(${start},${end})`;
					}
					return str;
				}
				case "DataView": {
					let str = `new DataView`;
					if (!names.has(thing.buffer)) str += `(new Uint8Array([${new Uint8Array(thing.buffer)}]).buffer`;
					else str += `(${stringify(thing.buffer)}`;
					if (thing.byteLength !== thing.buffer.byteLength) str += `,${thing.byteOffset},${thing.byteLength}`;
					return str + ")";
				}
				case "ArrayBuffer": return `new Uint8Array([${new Uint8Array(thing).toString()}]).buffer`;
				case "Temporal.Duration":
				case "Temporal.Instant":
				case "Temporal.PlainDate":
				case "Temporal.PlainTime":
				case "Temporal.PlainDateTime":
				case "Temporal.PlainMonthDay":
				case "Temporal.PlainYearMonth":
				case "Temporal.ZonedDateTime": return `${type}.from(${stringify_string(thing.toString())})`;
				default:
					const keys = Object.keys(thing);
					const obj = keys.map((key) => `${safe_key(key)}:${stringify(thing[key])}`).join(",");
					if (Object.getPrototypeOf(thing) === null) return keys.length > 0 ? `{${obj},__proto__:null}` : `{__proto__:null}`;
					return `{${obj}}`;
			}
		}
		const str = stringify(value);
		if (statements.length === 0) return str;
		return `(function(){${statements.join(";")};return ${str}}())`;
	}
	/**
	* Serialize the elements of `buffer`, read as `type`, as a comma-separated list.
	* The view is created from `type` rather than from the serialized value's own
	* constructor, which may be a subclass like Node's `Buffer` whose `toString`
	* decodes the bytes instead of listing them.
	* `BigInt64Array`/`BigUint64Array` elements are bigints and must be written
	* with an `n` suffix, otherwise the emitted `new BigInt64Array([...])` throws.
	* @param {string} type
	* @param {ArrayBufferLike} buffer
	*/
	function stringify_typed_array_elements(type, buffer) {
		const array = new globalThis[type](buffer);
		if (type === "BigInt64Array" || type === "BigUint64Array") return Array.from(array, (element) => `${element}n`).join(",");
		if (array instanceof Float32Array || array instanceof Float64Array || typeof Float16Array !== "undefined" && array instanceof Float16Array) return Array.from(array, (element) => Object.is(element, -0) ? "-0" : `${element}`).join(",");
		return array.toString();
	}
	/** @param {string} c */
	function escape_unsafe_char(c) {
		return escaped[c] || c;
	}
	/** @param {string} str */
	function escape_unsafe_chars(str) {
		return str.replace(unsafe_chars, escape_unsafe_char);
	}
	/** @param {string} key */
	function safe_key(key) {
		return /^[_$a-zA-Z][_$a-zA-Z0-9]*$/.test(key) ? key : escape_unsafe_chars(JSON.stringify(key));
	}
	/** @param {string} key */
	function safe_prop(key) {
		return /^[_$a-zA-Z][_$a-zA-Z0-9]*$/.test(key) ? `.${key}` : `[${escape_unsafe_chars(JSON.stringify(key))}]`;
	}
	/** @param {any} thing */
	function stringify_primitive(thing) {
		const type = typeof thing;
		if (type === "string") return stringify_string(thing);
		if (thing === void 0) return "void 0";
		if (thing === 0 && 1 / thing < 0) return "-0";
		const str = String(thing);
		if (type === "number") return str.replace(/^(-)?0\./, "$1.");
		if (type === "bigint") return thing + "n";
		return str;
	}
	// node_modules/svelte/src/internal/server/renderer.js
	/** @import { Component } from 'svelte' */
	/** @import { HydratableContext, SSRContext } from './types.js' */
	/** @import { Csp, RenderOutput, SyncRenderOutput, Sha256Source } from '../../server/public.js' */
	/** @import { MaybePromise } from '#shared' */
	/** @typedef {'head' | 'body'} RendererType */
	/** @typedef {{ [key in RendererType]: string }} AccumulatedContent */
	/**
	* @typedef {string | Renderer} RendererItem
	*/
	var RenderResult = class {
		/** @type {() => AccumulatedContent} */
		#render;
		/** @type {() => Promise<AccumulatedContent & { hashes: { script: Sha256Source[] } }>} */
		#render_async;
		/** @type {AccumulatedContent | undefined} */
		#sync;
		/** @type {{ script: '' }} */
		#hashes = { script: "" };
		/** @type {Promise<AccumulatedContent & { hashes: { script: Sha256Source[] } }> | undefined} */
		#promise;
		/**
		* @param {() => AccumulatedContent} render
		* @param {() => Promise<AccumulatedContent & { hashes: { script: Sha256Source[] } }>} render_async
		*/
		constructor(render, render_async) {
			this.#render = render;
			this.#render_async = render_async;
		}
		#get() {
			return this.#sync ??= this.#render();
		}
		get html() {
			return this.#get().body;
		}
		get head() {
			return this.#get().head;
		}
		get body() {
			return this.#get().body;
		}
		get hashes() {
			return this.#hashes;
		}
		/**
		* This is not type-safe, but honestly it's the best I can do right now, and it's a straightforward function.
		*
		* @template TResult1
		* @template [TResult2=never]
		* @param {(value: SyncRenderOutput) => TResult1} onfulfilled
		* @param {(reason: unknown) => TResult2} onrejected
		*/
		then(onfulfilled, onrejected) {
			if (!async_mode_flag) {
				const result = this.#get();
				const user_result = onfulfilled({
					head: result.head,
					body: result.body,
					html: result.body,
					hashes: { script: [] }
				});
				return Promise.resolve(user_result);
			}
			this.#promise ??= this.#render_async().then((result) => {
				Object.defineProperty(result, "html", { get: () => {
					html_deprecated();
				} });
				return result;
			});
			return this.#promise.then((result) => onfulfilled(result), onrejected);
		}
	};
	/**
	* Renderers are basically a tree of `string | Renderer`s, where each `Renderer` in the tree represents
	* work that may or may not have completed. A renderer can be {@link collect}ed to aggregate the
	* content from itself and all of its children, but this will throw if any of the children are
	* performing asynchronous work. To asynchronously collect a renderer, just `await` it.
	*
	* The `string` values within a renderer are always associated with the {@link type} of that renderer. To switch types,
	* call {@link child} with a different `type` argument.
	*/
	var Renderer$1 = class Renderer$1 {
		/**
		* The contents of the renderer.
		* @type {RendererItem[]}
		*/
		#out = [];
		/**
		* Any `onDestroy` callbacks registered during execution of this renderer.
		* @type {(() => void)[] | undefined}
		*/
		#on_destroy = void 0;
		/**
		* Whether this renderer is a component body.
		* @type {boolean}
		*/
		#is_component_body = false;
		/** @type {boolean} */
		#is_title = false;
		/**
		* If set, this renderer is an error boundary. When async collection
		* of the children fails, the failed snippet is rendered instead.
		* @type {{
		* 	failed: (renderer: Renderer, error: unknown, reset: () => void) => void;
		* 	transformError: (error: unknown) => unknown;
		* 	context: SSRContext | null;
		* } | null}
		*/
		#boundary = null;
		/**
		* The type of string content that this renderer is accumulating.
		* @type {RendererType}
		*/
		type;
		/** @type {Renderer | undefined} */
		#parent;
		/**
		* Asynchronous work associated with this renderer
		* @type {Promise<void> | undefined}
		*/
		promise = void 0;
		/**
		* State which is associated with the content tree as a whole.
		* It will be re-exposed, uncopied, on all children.
		* @type {SSRState}
		* @readonly
		*/
		global;
		/**
		* State that is local to the branch it is declared in.
		* It will be shallow-copied to all children.
		*
		* @type {{ select_value: any, multiple: boolean }}
		*/
		local;
		/**
		* @param {SSRState} global
		* @param {Renderer | undefined} [parent]
		*/
		constructor(global, parent) {
			this.#parent = parent;
			this.global = global;
			this.local = parent ? { ...parent.local } : {
				select_value: void 0,
				multiple: false
			};
			this.type = parent ? parent.type : "body";
		}
		/**
		* @param {(renderer: Renderer) => void} fn
		*/
		head(fn) {
			const head = new Renderer$1(this.global, this);
			head.type = "head";
			this.#out.push(head);
			head.child(fn);
		}
		/**
		* @param {Array<Promise<void>>} blockers
		* @param {(renderer: Renderer) => void} fn
		*/
		async_block(blockers, fn) {
			this.#out.push(BLOCK_OPEN);
			this.async(blockers, fn);
			this.#out.push(BLOCK_CLOSE);
		}
		/**
		* @param {Array<Promise<void>>} blockers
		* @param {(renderer: Renderer) => void} fn
		*/
		async(blockers, fn) {
			let callback = fn;
			if (blockers.length > 0) {
				const context = ssr_context;
				callback = (renderer) => {
					return Promise.all(blockers).then(() => {
						const previous_context = ssr_context;
						try {
							set_ssr_context(context);
							return fn(renderer);
						} finally {
							set_ssr_context(previous_context);
						}
					});
				};
			}
			this.child(callback);
		}
		/**
		* @param {Array<() => void>} thunks
		*/
		run(thunks) {
			const context = ssr_context;
			let promise = Promise.resolve(thunks[0]());
			const promises = [promise];
			if (context !== null && thunks.length > 1) context.i = true;
			for (const fn of thunks.slice(1)) {
				promise = promise.then(() => {
					const previous_context = ssr_context;
					set_ssr_context(context);
					try {
						return fn();
					} finally {
						set_ssr_context(previous_context);
					}
				});
				promises.push(promise);
			}
			promise.catch(noop$2);
			this.promise = this.global.track(promise);
			return promises;
		}
		/**
		* @param {(renderer: Renderer) => MaybePromise<void>} fn
		*/
		child_block(fn) {
			this.#out.push(BLOCK_OPEN);
			this.child(fn);
			this.#out.push(BLOCK_CLOSE);
		}
		/**
		* Create a child renderer. The child renderer inherits the state from the parent,
		* but has its own content.
		* @param {(renderer: Renderer) => MaybePromise<void>} fn
		*/
		child(fn) {
			const child = new Renderer$1(this.global, this);
			this.#out.push(child);
			const parent = ssr_context;
			set_ssr_context({
				...ssr_context,
				p: parent,
				c: null,
				r: child,
				i: ssr_context?.i ?? false
			});
			const result = fn(child);
			set_ssr_context(parent);
			if (result instanceof Promise) {
				result.catch(noop$2);
				result.finally(() => set_ssr_context(null)).catch(noop$2);
				if (child.global.mode === "sync") await_invalid();
				child.promise = child.global.track(result);
			}
			return child;
		}
		/**
		* Render children inside an error boundary. If the children throw and the API-level
		* `transformError` transform handles the error (doesn't re-throw), the `failed` snippet is
		* rendered instead. Otherwise the error propagates.
		*
		* @param {{ failed?: (renderer: Renderer, error: unknown, reset: () => void) => void }} props
		* @param {(renderer: Renderer) => MaybePromise<void>} children_fn
		*/
		boundary(props, children_fn) {
			const child = new Renderer$1(this.global, this);
			this.#out.push(child);
			const parent_context = ssr_context;
			if (props.failed) child.#boundary = {
				failed: props.failed,
				transformError: this.global.transformError,
				context: parent_context
			};
			set_ssr_context({
				...ssr_context,
				p: parent_context,
				c: null,
				r: child,
				i: ssr_context?.i ?? false
			});
			try {
				const result = children_fn(child);
				set_ssr_context(parent_context);
				if (result instanceof Promise) {
					if (child.global.mode === "sync") await_invalid();
					result.catch(noop$2);
					child.promise = child.global.track(result);
				}
			} catch (error) {
				set_ssr_context(parent_context);
				const failed_snippet = props.failed;
				if (!failed_snippet) throw error;
				const result = this.global.transformError(error);
				child.#out.length = 0;
				child.#boundary = null;
				if (result instanceof Promise) {
					if (this.global.mode === "sync") await_invalid();
					child.promise = child.global.track(
						/** @type {Promise<unknown>} */
						result.then((transformed) => {
							set_ssr_context(parent_context);
							child.#out.push(Renderer$1.#serialize_failed_boundary(transformed));
							failed_snippet(child, transformed, noop$2);
							child.#out.push(BLOCK_CLOSE);
						})
					);
					child.promise.catch(noop$2);
				} else {
					child.#out.push(Renderer$1.#serialize_failed_boundary(result));
					failed_snippet(child, result, noop$2);
					child.#out.push(BLOCK_CLOSE);
				}
			}
		}
		/**
		* Create a component renderer. The component renderer inherits the state from the parent,
		* but has its own content. It is treated as an ordering boundary for ondestroy callbacks.
		* @param {(renderer: Renderer) => MaybePromise<void>} fn
		* @param {Function} [component_fn]
		* @returns {void}
		*/
		component(fn, component_fn) {
			push(component_fn);
			this.child((renderer) => {
				renderer.#is_component_body = true;
				return fn(renderer);
			});
			pop();
		}
		/**
		* @param {Record<string, any>} attrs
		* @param {(renderer: Renderer) => void} fn
		* @param {string | undefined} [css_hash]
		* @param {Record<string, boolean> | undefined} [classes]
		* @param {Record<string, string> | undefined} [styles]
		* @param {number | undefined} [flags]
		* @param {boolean | undefined} [is_rich]
		* @returns {void}
		*/
		select(attrs, fn, css_hash, classes, styles, flags, is_rich) {
			const { value, defaultValue, ...select_attrs } = attrs;
			if (select_attrs.multiple === "") select_attrs.multiple = true;
			this.push(`<select${attributes(select_attrs, css_hash, classes, styles, flags)}>`);
			this.child((renderer) => {
				renderer.local.select_value = value === void 0 ? defaultValue : value;
				renderer.local.multiple = !!select_attrs.multiple;
				fn(renderer);
			});
			this.push(`${is_rich ? EMPTY_COMMENT : ""}</select>`);
		}
		/**
		* @param {Record<string, any>} attrs
		* @param {string | number | boolean | ((renderer: Renderer) => void)} body
		* @param {string | undefined} [css_hash]
		* @param {Record<string, boolean> | undefined} [classes]
		* @param {Record<string, string> | undefined} [styles]
		* @param {number | undefined} [flags]
		* @param {boolean | undefined} [is_rich]
		*/
		option(attrs, body, css_hash, classes, styles, flags, is_rich) {
			this.#out.push(`<option${attributes(attrs, css_hash, classes, styles, flags)}`);
			/**
			* @param {Renderer} renderer
			* @param {any} value
			* @param {{ head?: string, body: any }} content
			*/
			const close = (renderer, value, { head, body }) => {
				if (has_own_property.call(attrs, "value")) value = attrs.value;
				var select_value = this.local.select_value;
				if (this.local.multiple && is_array(select_value) ? select_value.includes(value) : value === select_value) renderer.#out.push(" selected=\"\"");
				renderer.#out.push(`>${body}${is_rich ? EMPTY_COMMENT : ""}</option>`);
				if (head) renderer.head((child) => child.push(head));
			};
			if (typeof body === "function") this.child((renderer) => {
				const r = new Renderer$1(this.global, this);
				body(r);
				if (this.global.mode === "async") return r.#collect_content_async().then((content) => {
					close(renderer, content.body.replaceAll("<!---->", ""), content);
				});
				else {
					const content = r.#collect_content();
					close(renderer, content.body.replaceAll("<!---->", ""), content);
				}
			});
			else close(this, body, { body: escape_html(body) });
		}
		/**
		* @param {(renderer: Renderer) => void} fn
		*/
		title(fn) {
			const title = new Renderer$1(this.global, this);
			title.type = "head";
			title.#is_title = true;
			this.#out.push(title);
			title.child(fn);
		}
		/**
		* @param {string | (() => Promise<string>)} content
		*/
		push(content) {
			if (typeof content === "function") this.child(async (renderer) => renderer.push(await content()));
			else this.#out.push(content);
		}
		/**
		* @param {() => void} fn
		*/
		on_destroy(fn) {
			(this.#on_destroy ??= []).push(fn);
		}
		/**
		* @deprecated this is needed for legacy component bindings
		*/
		copy() {
			const copy = new Renderer$1(this.global, this.#parent);
			copy.type = this.type;
			copy.#is_title = this.#is_title;
			copy.#out = this.#out.map((item) => item instanceof Renderer$1 ? item.copy() : item);
			copy.promise = this.promise;
			return copy;
		}
		/**
		* @param {Renderer} other
		* @deprecated this is needed for legacy component bindings
		*/
		subsume(other) {
			if (this.global.mode !== other.global.mode) throw new Error("invariant: A renderer cannot switch modes. If you're seeing this, there's a compiler bug. File an issue!");
			this.local = other.local;
			this.#out = other.#out.map((item, i) => {
				const current = this.#out[i];
				if (current instanceof Renderer$1 && item instanceof Renderer$1) {
					current.subsume(item);
					return current;
				}
				return item;
			});
			this.promise = other.promise;
			this.type = other.type;
			this.#is_title = other.#is_title;
		}
		get length() {
			return this.#out.length;
		}
		/**
		* Creates the hydration comment that marks the start of a failed boundary.
		* The error is JSON-serialized and embedded inside an HTML comment for the client
		* to parse during hydration. The JSON is escaped to prevent `-->` or `<!--` sequences
		* from breaking out of the comment (XSS). Uses unicode escapes which `JSON.parse()`
		* handles transparently.
		* @param {unknown} error
		* @returns {string}
		*/
		static #serialize_failed_boundary(error) {
			return `<!--[?${JSON.stringify(error).replace(/>/g, "\\u003e").replace(/</g, "\\u003c")}-->`;
		}
		/**
		* Only available on the server and when compiling with the `server` option.
		* Takes a component and returns an object with `body` and `head` properties on it, which you can use to populate the HTML when server-rendering your app.
		* @template {Record<string, any>} Props
		* @param {Component<Props>} component
		* @param {{ props?: Omit<Props, '$$slots' | '$$events'>; context?: Map<any, any>; idPrefix?: string; csp?: Csp }} [options]
		* @returns {RenderOutput}
		*/
		static render(component, options = {}) {
			return new RenderResult(() => Renderer$1.#render(component, options), () => init_render_context().then(() => with_render_context(() => Renderer$1.#render_async(component, options))));
		}
		/**
		* runs onDestroy callbacks deepest component first, each with its child renderers in document order
		* only call once the content has been collected
		* @param {boolean} suppress_errors so callback errors on a failed render do not mask the render error
		*/
		#run_on_destroy(suppress_errors) {
			let first_error;
			let has_error = false;
			/**
			* @param {Renderer} renderer
			* @param {Array<() => void>} callbacks callbacks of the enclosing component
			*/
			const visit = (renderer, callbacks) => {
				if (renderer.#is_component_body) callbacks = [];
				if (renderer.#on_destroy) push_array(callbacks, renderer.#on_destroy);
				for (const child of renderer.#out) if (child instanceof Renderer$1) visit(child, callbacks);
				if (!renderer.#is_component_body) return;
				for (const cleanup of callbacks) try {
					cleanup();
				} catch (error) {
					if (!suppress_errors && !has_error) {
						first_error = error;
						has_error = true;
					}
				}
			};
			visit(this, []);
			if (has_error) throw first_error;
		}
		/**
		* @param {'sync' | 'async'} mode
		* @param {{ idPrefix?: string; csp?: Csp; transformError?: (error: unknown) => unknown }} options
		* @returns {Renderer}
		*/
		static #create(mode, options) {
			if (options.idPrefix?.includes("--")) invalid_id_prefix();
			return new Renderer$1(new SSRState(mode, options.idPrefix ? options.idPrefix + "-" : "", options.csp, options.transformError));
		}
		/**
		* Render a component. Throws if any of the children are performing asynchronous work.
		*
		* @template {Record<string, any>} Props
		* @param {Component<Props>} component
		* @param {{ props?: Omit<Props, '$$slots' | '$$events'>; context?: Map<any, any>; idPrefix?: string }} options
		* @returns {AccumulatedContent}
		*/
		static #render(component, options) {
			var previous_context = ssr_context;
			const renderer = Renderer$1.#create("sync", options);
			/** @type {AccumulatedContent | undefined} */
			let result;
			let render_error;
			let failed = false;
			try {
				try {
					Renderer$1.#open_render(renderer, component, options);
					result = Renderer$1.#close_render(renderer.#collect_content(), renderer);
				} catch (error) {
					render_error = error;
					failed = true;
				}
				renderer.#run_on_destroy(failed);
				if (failed) throw render_error;
				return result;
			} finally {
				renderer.global.abort();
				set_ssr_context(previous_context);
			}
		}
		/**
		* Render a component.
		*
		* @template {Record<string, any>} Props
		* @param {Component<Props>} component
		* @param {{ props?: Omit<Props, '$$slots' | '$$events'>; context?: Map<any, any>; idPrefix?: string; csp?: Csp }} options
		* @returns {Promise<AccumulatedContent & { hashes: { script: Sha256Source[] } }>}
		*/
		static async #render_async(component, options) {
			const previous_context = ssr_context;
			const renderer = Renderer$1.#create("async", options);
			/** @type {(AccumulatedContent & { hashes: { script: Sha256Source[] } }) | undefined} */
			let result;
			let render_error;
			let failed = false;
			try {
				try {
					Renderer$1.#open_render(renderer, component, options);
					const content = await renderer.#collect_content_async();
					const hydratables = await renderer.#collect_hydratables();
					if (hydratables !== null) content.head = hydratables + content.head;
					result = Renderer$1.#close_render(content, renderer);
				} catch (error) {
					render_error = error;
					failed = true;
					renderer.global.abort();
					await renderer.global.settle();
				}
				renderer.#run_on_destroy(failed);
				if (failed) throw render_error;
				return result;
			} finally {
				set_ssr_context(previous_context);
				renderer.global.abort();
			}
		}
		/**
		* Collect all of the code from the `out` array and return it as a string, or a promise resolving to a string.
		* @param {AccumulatedContent} content
		* @returns {AccumulatedContent}
		*/
		#collect_content(content = {
			head: "",
			body: ""
		}) {
			for (const item of this.#out) if (typeof item === "string") content[this.type] += item;
			else if (item.#is_title) this.global.title = item.#collect_content().head;
			else item.#collect_content(content);
			return content;
		}
		/**
		* Collect all of the code from the `out` array and return it as a string.
		* @param {AccumulatedContent} content
		* @returns {Promise<AccumulatedContent>}
		*/
		async #collect_content_async(content = {
			head: "",
			body: ""
		}) {
			await this.promise;
			for (const item of this.#out) if (typeof item === "string") content[this.type] += item;
			else if (item.#is_title) this.global.title = (await item.#collect_content_async()).head;
			else if (item.#boundary) {
				/** @type {AccumulatedContent} */
				const boundary_content = {
					head: "",
					body: ""
				};
				const title = this.global.title;
				try {
					await item.#collect_content_async(boundary_content);
					content.head += boundary_content.head;
					content.body += boundary_content.body;
				} catch (error) {
					this.global.title = title;
					const { context, failed, transformError } = item.#boundary;
					set_ssr_context(context);
					let promise = transformError(error);
					set_ssr_context(null);
					let transformed = await promise;
					set_ssr_context(context);
					const failed_renderer = new Renderer$1(item.global, item);
					failed_renderer.type = item.type;
					failed_renderer.#out.push(Renderer$1.#serialize_failed_boundary(transformed));
					failed(failed_renderer, transformed, noop$2);
					failed_renderer.#out.push(BLOCK_CLOSE);
					await failed_renderer.#collect_content_async(content);
				}
			} else await item.#collect_content_async(content);
			return content;
		}
		async #collect_hydratables() {
			const ctx = get_render_context().hydratable;
			for (const [_, key] of ctx.unresolved_promises) unresolved_hydratable(key, ctx.lookup.get(key)?.stack ?? "<missing stack trace>");
			for (const comparison of ctx.comparisons) await comparison;
			return await this.#hydratable_block(ctx);
		}
		/**
		* @template {Record<string, any>} Props
		* @param {Renderer} renderer
		* @param {import('svelte').Component<Props>} component
		* @param {{ props?: Omit<Props, '$$slots' | '$$events'>; context?: Map<any, any>; idPrefix?: string; csp?: Csp; transformError?: (error: unknown) => unknown }} options
		* @returns {void}
		*/
		static #open_render(renderer, component, options) {
			var previous_context = ssr_context;
			try {
				set_ssr_context({
					p: null,
					c: options.context ?? null,
					r: renderer,
					i: false
				});
				renderer.push(BLOCK_OPEN);
				component(renderer, options.props ?? {});
				renderer.push(BLOCK_CLOSE);
			} finally {
				set_ssr_context(previous_context);
			}
		}
		/**
		* @param {AccumulatedContent} content
		* @param {Renderer} renderer
		* @returns {AccumulatedContent & { hashes: { script: Sha256Source[] } }}
		*/
		static #close_render(content, renderer) {
			let head = content.head + renderer.global.title;
			let body = content.body;
			for (const { hash, code } of renderer.global.css) head += `<style id="${hash}">${code}</style>`;
			return {
				head,
				body,
				hashes: { script: renderer.global.csp.script_hashes }
			};
		}
		/**
		* @param {HydratableContext} ctx
		*/
		async #hydratable_block(ctx) {
			if (ctx.lookup.size === 0) return null;
			let entries = [];
			let has_promises = false;
			for (const [k, v] of ctx.lookup) {
				if (v.promises) {
					has_promises = true;
					for (const p of v.promises) await p;
				}
				entries.push(`[${uneval(k)},${v.serialized}]`);
			}
			let prelude = `const h = (window.__svelte ??= {}).h ??= new Map();`;
			if (has_promises) prelude = `const r = (v) => Promise.resolve(v);
				${prelude}`;
			const body = `
			{
				${prelude}

				for (const [k, v] of [
					${entries.join(",\n					")}
				]) {
					h.set(k, v);
				}
			}
		`;
			let csp_attr = "";
			if (this.global.csp.nonce) csp_attr = ` nonce="${this.global.csp.nonce}"`;
			else if (this.global.csp.hash) {
				const hash = await sha256(body);
				this.global.csp.script_hashes.push(`sha256-${hash}`);
			}
			return `\n\t\t<script${csp_attr}>${body}<\/script>`;
		}
	};
	var SSRState = class {
		/** @readonly @type {Csp & { script_hashes: Sha256Source[] }} */
		csp;
		/** @readonly @type {'sync' | 'async'} */
		mode;
		/** @readonly @type {() => string} */
		uid;
		/** @readonly @type {Set<{ hash: string; code: string }>} */
		css = /* @__PURE__ */ new Set();
		/** set while collecting so the last title in document order wins */
		title = "";
		/** @type {Set<Promise<unknown>>} */
		#pending = /* @__PURE__ */ new Set();
		/** @type {AbortController | null} */
		#controller = null;
		#aborted = false;
		/**
		* `transformError` passed to `render`. Called when an error boundary catches an error.
		* Throws by default if unset in `render`.
		* @type {(error: unknown) => unknown}
		*/
		transformError;
		/**
		* @param {'sync' | 'async'} mode
		* @param {string} id_prefix
		* @param {Csp} csp
		* @param {((error: unknown) => unknown) | undefined} [transformError]
		*/
		constructor(mode, id_prefix = "", csp = { hash: false }, transformError) {
			this.mode = mode;
			this.csp = {
				...csp,
				script_hashes: []
			};
			this.transformError = transformError ?? ((error) => {
				throw error;
			});
			let uid = 1;
			this.uid = () => `${id_prefix}s${uid++}`;
		}
		/**
		* @template T
		* @param {Promise<T>} promise
		* @returns {Promise<T>}
		*/
		track(promise) {
			this.#pending.add(promise);
			promise.then(() => this.#pending.delete(promise), () => this.#pending.delete(promise));
			return promise;
		}
		async settle() {
			while (this.#pending.size > 0) await Promise.allSettled([...this.#pending]);
		}
		abort() {
			if (this.#aborted) return;
			this.#aborted = true;
			this.#controller?.abort(STALE_REACTION);
		}
		get_abort_signal() {
			const controller = this.#controller ??= new AbortController();
			if (this.#aborted) controller.abort(STALE_REACTION);
			return controller.signal;
		}
	};
	// node_modules/svelte/src/internal/server/index.js
	var INVALID_ATTR_NAME_CHAR_REGEX = /[\s'">/=\u{FDD0}-\u{FDEF}\u{FFFE}\u{FFFF}\u{1FFFE}\u{1FFFF}\u{2FFFE}\u{2FFFF}\u{3FFFE}\u{3FFFF}\u{4FFFE}\u{4FFFF}\u{5FFFE}\u{5FFFF}\u{6FFFE}\u{6FFFF}\u{7FFFE}\u{7FFFF}\u{8FFFE}\u{8FFFF}\u{9FFFE}\u{9FFFF}\u{AFFFE}\u{AFFFF}\u{BFFFE}\u{BFFFF}\u{CFFFE}\u{CFFFF}\u{DFFFE}\u{DFFFF}\u{EFFFE}\u{EFFFF}\u{FFFFE}\u{FFFFF}\u{10FFFE}\u{10FFFF}]/u;
	/**
	* Only available on the server and when compiling with the `server` option.
	* Takes a component and returns an object with `body` and `head` properties on it, which you can use to populate the HTML when server-rendering your app.
	* @template {Record<string, any>} Props
	* @param {Component<Props> | ComponentType<SvelteComponent<Props>>} component
	* @param {{ props?: Omit<Props, '$$slots' | '$$events'>; context?: Map<any, any>; idPrefix?: string; csp?: Csp; transformError?: (error: unknown) => unknown }} [options]
	* @returns {RenderOutput}
	*/
	function render$2(component, options = {}) {
		if (options.csp?.hash && options.csp.nonce) invalid_csp();
		return Renderer$1.render(component, options);
	}
	/**
	* @param {Record<string, unknown>} attrs
	* @param {string} [css_hash]
	* @param {Record<string, boolean>} [classes]
	* @param {Record<string, string>} [styles]
	* @param {number} [flags]
	* @returns {string}
	*/
	function attributes(attrs, css_hash, classes, styles, flags = 0) {
		if (styles) attrs.style = to_style(attrs.style, styles);
		if (attrs.class) attrs.class = clsx(attrs.class);
		if (css_hash || classes) attrs.class = to_class(attrs.class, css_hash, classes);
		let attr_str = "";
		let name;
		const is_html = (flags & 1) === 0;
		const lowercase = (flags & 2) === 0;
		const is_input = (flags & 4) !== 0;
		const names = Object.keys(attrs);
		outer: for (let i = 0; i < names.length; i++) {
			name = names[i];
			if (typeof attrs[name] === "function") continue;
			if (name[0] === "$" && name[1] === "$") continue;
			if (name === "" || INVALID_ATTR_NAME_CHAR_REGEX.test(name)) continue;
			var value = attrs[name];
			var lower = name.toLowerCase();
			if (lowercase) name = lower;
			if (lower.length > 2 && lower.startsWith("on")) continue;
			if (is_input) {
				if (name === "defaultvalue" || name === "defaultchecked") {
					name = name === "defaultvalue" ? "value" : "checked";
					if (name in attrs) continue;
					for (let j = 0; j < names.length; j++) if (names[j].toLowerCase() === name) continue outer;
				}
			}
			attr_str += attr(name, value, is_html && is_boolean_attribute(name));
		}
		return attr_str;
	}
	/**
	* @param {Record<string, unknown>[]} props
	* @returns {Record<string, unknown>}
	*/
	function spread_props(props) {
		/** @type {Record<string, unknown>} */
		const merged_props = {};
		let key;
		for (let i = 0; i < props.length; i++) {
			const obj = props[i];
			if (obj == null) continue;
			for (key of Object.keys(obj)) {
				const desc = Object.getOwnPropertyDescriptor(obj, key);
				if (desc) Object.defineProperty(merged_props, key, desc);
				else merged_props[key] = obj[key];
			}
		}
		return merged_props;
	}
	/**
	* @param {any} value
	* @param {string | undefined} [hash]
	* @param {Record<string, boolean>} [directives]
	*/
	function attr_class(value, hash, directives) {
		var result = to_class(value, hash, directives);
		return result ? ` class="${escape_html(result, true)}"` : "";
	}
	/**
	* @param {any} value
	* @param {Record<string,any>|[Record<string,any>,Record<string,any>]} [directives]
	*/
	function attr_style(value, directives) {
		var result = to_style(value, directives);
		return result ? ` style="${escape_html(result, true)}"` : "";
	}
	/** @param {any} array_like_or_iterator */
	function ensure_array_like(array_like_or_iterator) {
		if (array_like_or_iterator) return array_like_or_iterator.length !== void 0 ? array_like_or_iterator : Array.from(array_like_or_iterator);
		return [];
	}
	/**
	* @template V
	* @param {() => V} get_value
	*/
	function once(get_value) {
		let value = UNINITIALIZED;
		return () => {
			if (value === UNINITIALIZED) value = get_value();
			return value;
		};
	}
	/**
	* @template T
	* @param {()=>T} fn
	* @returns {(new_value?: T) => (T | void)}
	*/
	function derived(fn) {
		const get_value = ssr_context === null ? fn : once(fn);
		/** @type {T | undefined} */
		let updated_value;
		return function(new_value) {
			if (arguments.length === 0) return updated_value ?? get_value();
			updated_value = new_value;
			return updated_value;
		};
	}
	// src/Layout.svelte
	function Layout($$renderer, $$props) {
		let { appName, children } = $$props;
		$$renderer.push(`<div class="shell"><header><a href="/" class="brand">${escape_html(appName)}</a> <nav><ul><li><a href="/">Home</a></li> <li><a href="/todos">Todos</a></li> <li><a href="/projects">Projects</a></li> <li><a href="/reports">Reports</a></li> <li><a href="/settings">Settings</a></li></ul></nav></header> <main>`);
		children($$renderer);
		$$renderer.push(`<!----></main> <footer><p>${escape_html(appName)} hosting probe</p></footer></div>`);
	}
	// src/pages/Home.svelte
	var Home_exports = /* @__PURE__ */ __exportAll({ default: () => Home });
	function Home($$renderer, $$props) {
		let { appName, features } = $$props;
		Layout($$renderer, {
			appName,
			children: ($$renderer) => {
				$$renderer.push(`<section class="hero"><h1>Plan the week in one list</h1> <p>Todos, projects and reports for small teams.</p> <a href="/register" class="button">Start free</a></section> <section class="features"><!--[-->`);
				const each_array = ensure_array_like(features);
				for (let $$index = 0, $$length = each_array.length; $$index < $$length; $$index++) {
					let feature = each_array[$$index];
					$$renderer.push(`<article><h2>${escape_html(feature.title)}</h2> <p>${escape_html(feature.body)}</p> <a href="/features">Learn more</a></article>`);
				}
				$$renderer.push(`<!--]--></section>`);
			},
			$$slots: { default: true }
		});
	}
	// src/pages/Todos/Index.svelte
	var Index_exports = /* @__PURE__ */ __exportAll({ default: () => Index });
	function Index($$renderer, $$props) {
		$$renderer.component(($$renderer) => {
			let { appName, auth, todos, pagination, filters } = $$props;
			const priorities = [
				"Low",
				"Normal",
				"High"
			];
			Layout($$renderer, {
				appName,
				children: ($$renderer) => {
					$$renderer.push(`<h1>Todos</h1> <p>Signed in as ${escape_html(auth.email)}</p> <form><input type="search" name="search"${attr("value", filters.search)} aria-label="Search"/> `);
					$$renderer.select({
						name: "status",
						value: filters.status,
						"aria-label": "Status"
					}, ($$renderer) => {
						$$renderer.option({ value: "all" }, ($$renderer) => {
							$$renderer.push(`All`);
						});
						$$renderer.option({ value: "open" }, ($$renderer) => {
							$$renderer.push(`Open`);
						});
						$$renderer.option({ value: "done" }, ($$renderer) => {
							$$renderer.push(`Done`);
						});
					});
					$$renderer.push(` <button type="submit">Filter</button></form> <table><thead><tr><th>Done</th><th>Title</th><th>Tags</th><th>Assignee</th><th>Due</th><th>Priority</th><th>Progress</th><th>Actions</th></tr></thead><tbody><!--[-->`);
					const each_array = ensure_array_like(todos);
					for (let $$index_1 = 0, $$length = each_array.length; $$index_1 < $$length; $$index_1++) {
						let todo = each_array[$$index_1];
						$$renderer.push(`<tr${attr_class(clsx(todo.done ? "done" : void 0))}><td><input type="checkbox"${attr("checked", todo.done, true)} readonly=""${attr("aria-label", `Done: ${todo.title}`)}/></td><td><a${attr("href", `/todos/${todo.id}`)}>${escape_html(todo.title)}</a> <p class="note">${escape_html(todo.note)}</p></td><td><ul class="tags"><!--[-->`);
						const each_array_1 = ensure_array_like(todo.tags);
						for (let $$index = 0, $$length = each_array_1.length; $$index < $$length; $$index++) {
							let tag = each_array_1[$$index];
							$$renderer.push(`<li><span>${escape_html(tag)}</span></li>`);
						}
						$$renderer.push(`<!--]--></ul></td><td><span class="avatar">${escape_html(todo.assignee.slice(0, 2).toUpperCase())}</span> <span>${escape_html(todo.assignee)}</span></td><td><time${attr("datetime", todo.dueAt)}>${escape_html(todo.dueAt.slice(0, 10))}</time></td><td><span${attr_class(`priority p${todo.priority}`)}>${escape_html(priorities[todo.priority])}</span></td><td><span class="progress"><span${attr_style("", { width: `${todo.progress}%` })}></span></span></td><td><button type="button">Edit</button> <button type="button">Delete</button></td></tr>`);
					}
					$$renderer.push(`<!--]--></tbody></table> <nav aria-label="Pagination"><a${attr("href", `/todos?page=${pagination.page - 1}`)}>Previous</a> <span>Page ${escape_html(pagination.page)} of ${escape_html(Math.ceil(pagination.total / pagination.perPage))}</span> <a${attr("href", `/todos?page=${pagination.page + 1}`)}>Next</a></nav>`);
				},
				$$slots: { default: true }
			});
		});
	}
	// node_modules/es-toolkit/dist/_internal/globalThis.mjs
	var globalThis_ = typeof globalThis === "object" && globalThis || typeof window === "object" && window || typeof self === "object" && self || typeof global === "object" && global || (function() {
		return this;
	})();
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
	function noop$1() {}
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
		return isEqualWith(a, b, noop$1);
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
		return mergeWith(object, ...sources, noop$1);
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
	var noop = () => {};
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
				onCancelToken: options.onCancelToken || noop,
				onBefore: options.onBefore || noop,
				onBeforeUpdate: options.onBeforeUpdate || noop,
				onStart: options.onStart || noop,
				onProgress: options.onProgress || noop,
				onFinish: options.onFinish || noop,
				onCancel: options.onCancel || noop,
				onSuccess: options.onSuccess || noop,
				onError: options.onError || noop,
				onHttpException: options.onHttpException || noop,
				onNetworkError: options.onNetworkError || noop,
				onFlash: options.onFlash || noop,
				onPrefetched: options.onPrefetched || noop,
				onPrefetching: options.onPrefetching || noop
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
	// node_modules/svelte/src/index-server.js
	function mount() {
		lifecycle_function_unavailable("mount");
	}
	function hydrate() {
		lifecycle_function_unavailable("hydrate");
	}
	// node_modules/@inertiajs/svelte/dist/hydration.js
	var HydrationContextKey = Symbol("InertiaHydrationContext");
	function setHydrationContext(state) {
		setContext(HydrationContextKey, state);
	}
	// node_modules/@inertiajs/svelte/dist/layoutProps.svelte.js
	var store = createLayoutPropsStore();
	var storeState = {
		shared: {},
		named: {}
	};
	store.subscribe(() => {
		const snapshot = store.get();
		storeState.shared = snapshot.shared;
		storeState.named = snapshot.named;
	});
	function resetLayoutProps() {
		store.reset();
		const snapshot = store.get();
		storeState.shared = snapshot.shared;
		storeState.named = snapshot.named;
	}
	// node_modules/@inertiajs/svelte/dist/page.svelte.js
	var page = {
		component: "",
		props: {},
		url: "",
		version: null
	};
	function setPage(newPage) {
		Object.assign(page, newPage);
	}
	// node_modules/@inertiajs/svelte/dist/components/Render.svelte
	var h = (component, propsOrChildren, childrenOrKey, key = null) => {
		const hasProps = typeof propsOrChildren === "object" && propsOrChildren !== null && !Array.isArray(propsOrChildren);
		return {
			component,
			key: hasProps ? key : typeof childrenOrKey === "number" ? childrenOrKey : null,
			props: hasProps ? propsOrChildren : {},
			children: hasProps ? Array.isArray(childrenOrKey) ? childrenOrKey : childrenOrKey !== null ? [childrenOrKey] : [] : Array.isArray(propsOrChildren) ? propsOrChildren : propsOrChildren !== null ? [propsOrChildren] : []
		};
	};
	function Render_1($$renderer, $$props) {
		$$renderer.component(($$renderer) => {
			const { component, props = {}, children = [], key = null } = $$props;
			if (component) {
				$$renderer.push(`<!--[0--><!---->`);
				if (children.length > 0) {
					$$renderer.push("<!--[0-->");
					const SvelteComponent = component;
					if (SvelteComponent) {
						$$renderer.push("<!--[-->");
						SvelteComponent($$renderer, spread_props([props, {
							children: ($$renderer) => {
								$$renderer.push(`<!--[-->`);
								const each_array = ensure_array_like(children);
								for (let $$index = 0, $$length = each_array.length; $$index < $$length; $$index++) {
									let child = each_array[$$index];
									Render_1($$renderer, spread_props([child]));
								}
								$$renderer.push(`<!--]-->`);
							},
							$$slots: { default: true }
						}]));
						$$renderer.push("<!--]-->");
					} else {
						$$renderer.push("<!--[!-->");
						$$renderer.push("<!--]-->");
					}
				} else {
					$$renderer.push("<!--[-1-->");
					const SvelteComponent_1 = component;
					if (SvelteComponent_1) {
						$$renderer.push("<!--[-->");
						SvelteComponent_1($$renderer, spread_props([props]));
						$$renderer.push("<!--]-->");
					} else {
						$$renderer.push("<!--[!-->");
						$$renderer.push("<!--]-->");
					}
				}
				$$renderer.push(`<!--]-->`);
				$$renderer.push(`<!---->`);
			} else $$renderer.push("<!--[-1-->");
			$$renderer.push(`<!--]-->`);
		});
	}
	// node_modules/@inertiajs/svelte/dist/components/App.svelte
	function App($$renderer, $$props) {
		$$renderer.component(($$renderer) => {
			const { initialComponent, initialPage, resolveComponent, defaultLayout, serverRendered = true } = $$props;
			let component = initialComponent;
			let key = null;
			let page = {
				...initialPage,
				flash: initialPage.flash ?? {}
			};
			let renderProps = derived(() => resolveRenderProps(component, page, key));
			setPage(page);
			const isServer = typeof window === "undefined";
			setHydrationContext({ hydrated: !serverRendered });
			if (!isServer) router.init({
				initialPage,
				resolveComponent,
				swapComponent: async (args) => {
					setPage(args.page);
					component = args.component;
					page = args.page;
					key = args.preserveState ? key : Date.now();
					if (!args.preserveState) resetLayoutProps();
				},
				onFlash: (flash) => {
					page = {
						...page,
						flash
					};
				}
			});
			function isComponent(value) {
				if (!value) return false;
				if (typeof value === "function") return value.name !== "";
				if (typeof value === "object" && "$$" in value) return true;
				return false;
			}
			function isRenderFunction(value) {
				return typeof value === "function" && value.length === 2 && typeof value.prototype === "undefined";
			}
			function resolveRenderProps(component, page, key = null) {
				const child = h(component.default, page.props, [], key);
				if (component.layout && isRenderFunction(component.layout)) return component.layout(h, child);
				let effectiveLayout;
				let callbackProps = null;
				const layoutValue = component.layout;
				if (typeof layoutValue === "function" && layoutValue.length <= 1 && typeof layoutValue.prototype === "undefined") {
					const result = layoutValue(page.props);
					if (isPropsObjectOrCallback(result, isComponent)) {
						effectiveLayout = defaultLayout?.(page.component, page);
						callbackProps = result;
					} else effectiveLayout = result;
				} else if (isPropsObject(layoutValue, isComponent)) {
					effectiveLayout = defaultLayout?.(page.component, page);
					callbackProps = layoutValue;
				} else effectiveLayout = layoutValue ?? defaultLayout?.(page.component, page);
				return effectiveLayout ? resolveLayout(effectiveLayout, child, page.props, key, !!component.layout && !callbackProps, callbackProps) : child;
			}
			function resolveLayout(layout, child, pageProps, key, isFromPage = true, callbackProps = null) {
				if (isFromPage && isRenderFunction(layout)) return layout(h, child);
				let layouts = normalizeLayouts(layout, isComponent, isFromPage ? isRenderFunction : void 0);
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
					} : {
						shared: storeState.shared,
						named: storeState.named
					};
					return layouts.reduceRight((child, layout) => {
						return {
							...h(layout.component, {
								...pageProps,
								...layout.props,
								...dynamicProps.shared,
								...layout.name ? dynamicProps.named[layout.name] || {} : {}
							}, [child], key),
							name: layout.name
						};
					}, child);
				}
				return child;
			}
			Render_1($$renderer, spread_props([renderProps()]));
		});
	}
	// node_modules/@inertiajs/svelte/dist/components/formContext.js
	var [getFormContext, setFormContext] = createContext();
	// node_modules/@inertiajs/svelte/dist/createInertiaApp.js
	async function createInertiaApp({ id = "app", resolve, setup, progress = {}, page, defaults = {}, nonce, http: http$1, layout, live, serverHead, withApp, dev = false } = {}) {
		config.replace(defaults);
		if (nonce) config.set("nonce", nonce);
		if (http$1) http.setClient(http$1);
		if (live) configureLive(live);
		if (dev) exposeInterceptors();
		const isServer = typeof window === "undefined";
		const resolveComponent = (name, page) => Promise.resolve(resolve(name, page));
		if (isServer && !page) return async (page, render) => {
			const props = {
				initialPage: page,
				initialComponent: await resolveComponent(page.component, page),
				resolveComponent,
				defaultLayout: layout,
				serverRendered: true
			};
			let svelteApp;
			if (setup) {
				const result = await setup({
					el: null,
					App,
					props
				});
				if (!result) throw new Error("Inertia SSR setup function must return a render result ({ body, head })");
				svelteApp = result;
			} else {
				const context = /* @__PURE__ */ new Map();
				if (withApp) withApp(context, {
					ssr: true,
					page
				});
				svelteApp = await render(App, {
					props,
					context
				});
			}
			return {
				body: buildSSRBody(id, page, svelteApp.body),
				head: [...resolveServerHead(page, serverHead), svelteApp.head]
			};
		};
		const initialPage = page || getInitialPageFromDOM(id);
		const serverHeadManager = !isServer && serverHead ? createHeadManager(false, (title) => title, () => {}, resolveServerHead(initialPage, serverHead)) : null;
		const [initialComponent] = await Promise.all([resolveComponent(initialPage.component, initialPage), router.decryptHistory().catch(() => {})]);
		const el = isServer ? null : document.getElementById(id);
		const props = {
			initialPage,
			initialComponent,
			resolveComponent,
			defaultLayout: layout,
			serverRendered: isServer || el.hasAttribute("data-server-rendered")
		};
		if (isServer) {
			if (!setup) throw new Error("Inertia SSR requires a setup function that returns a render result ({ body, head })");
			const svelteApp = await setup({
				el: null,
				App,
				props
			});
			if (svelteApp) return {
				body: buildSSRBody(id, initialPage, svelteApp.body),
				head: [...resolveServerHead(initialPage, serverHead), svelteApp.head]
			};
			return;
		}
		const target = el;
		const isServerRendered = props.serverRendered;
		if (setup) await setup({
			el: target,
			App,
			props
		});
		else {
			const context = /* @__PURE__ */ new Map();
			if (withApp) withApp(context, {
				ssr: false,
				page: initialPage
			});
			if (isServerRendered) hydrate(App, {
				target,
				props,
				context
			});
			else mount(App, {
				target,
				props,
				context
			});
		}
		if (serverHeadManager) {
			const syncServerHead = (event) => {
				serverHeadManager.updateServerHead(resolveServerHead(event.detail.page, serverHead));
			};
			router.on("navigate", syncServerHead);
			router.on("clientVisit", syncServerHead);
		}
		if (progress) setupProgress(progress);
	}
	// node_modules/@inertiajs/svelte/dist/index.js
	var config = config$1.extend({});
	// src/embedded.js
	var pages = /* #__PURE__ */ Object.assign({
		"./pages/Home.svelte": Home_exports,
		"./pages/Todos/Index.svelte": Index_exports
	});
	var render = createInertiaApp({ resolve: (name) => pages[`./pages/${name}.svelte`] });
	globalThis.renderInertiaPage = async (json) => JSON.stringify(await (await render)(JSON.parse(json), render$2));
	globalThis.renderInertiaPageRaw = async (json) => {
		const { head, body } = await (await render)(JSON.parse(json), render$2);
		return head.join("\n") + "\n<!--inertia-body-->\n" + body;
	};
})();
