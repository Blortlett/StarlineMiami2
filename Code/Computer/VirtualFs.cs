using System;

namespace SpaceBox;

/// <summary>A file or folder on a <see cref="VirtualFs"/>.</summary>
public sealed class FsNode
{
	public string Name { get; set; }
	public FsNode Parent { get; set; }
	public bool IsDir { get; init; }

	/// <summary>Folder contents by name (folders only).</summary>
	public SortedDictionary<string, FsNode> Children { get; } = new( StringComparer.Ordinal );

	/// <summary>Text of a file.</summary>
	public string Content { get; set; } = "";

	/// <summary>A program: the computer app it starts (e.g. "terminal"), or null for a plain file.</summary>
	public string App { get; init; }

	public bool IsExecutable => App is not null;

	/// <summary>The account that owns this node ("root" for system files/folders). Decides who may read it (unless
	/// <see cref="Public"/>), write into it (folders) and delete it.</summary>
	public string Owner { get; set; } = VirtualFs.Root_;

	/// <summary>Anyone may read/list/run this node (system files, /apps). A user's own home is not public.</summary>
	public bool Public { get; set; }

	/// <summary>Absolute path, e.g. "/apps/chat" ("/" for the root).</summary>
	public string Path
	{
		get
		{
			if ( Parent is null ) return "/";
			var parts = new List<string>();
			for ( var n = this; n.Parent is not null; n = n.Parent ) parts.Add( n.Name );
			parts.Reverse();
			return "/" + string.Join( "/", parts );
		}
	}

	public int Size => IsDir ? Children.Count : Content.Length;
}

/// <summary>
/// A computer's disk: folders and text files in memory, kept by the host (<see cref="MachineProfile"/>). Regenerated
/// deterministically from the machine's seed when the server restarts, so a machine always looks the same; edits made
/// while the server runs are lost on restart. Each login account has a home under <c>/home</c>, shown as <c>~</c>.
/// Nodes have an <see cref="FsNode.Owner"/> and a <see cref="FsNode.Public"/> flag, so a guest can look around the
/// system folders but not read the owner's files. Limits keep one player from filling the host's memory.
/// </summary>
public sealed class VirtualFs
{
	public const int MaxNodes = 600;
	public const int MaxFileLength = 16 * 1024;
	public const int MaxNameLength = 48;

	/// <summary>The super-user: owns the system files and /apps. Not a login account.</summary>
	public const string Root_ = "root";

	public FsNode Root { get; } = new() { Name = "", IsDir = true, Owner = Root_, Public = true };

	int _count = 1;

	public FsNode Add( FsNode dir, FsNode node )
	{
		node.Parent = dir;
		dir.Children[node.Name] = node;
		_count++;
		return node;
	}

	public bool Full => _count >= MaxNodes;

	public void Remove( FsNode node )
	{
		if ( node.Parent is null ) return;
		node.Parent.Children.Remove( node.Name );
		_count -= Count( node );
		node.Parent = null;
	}

	static int Count( FsNode n ) => 1 + (n.IsDir ? n.Children.Values.Sum( Count ) : 0);

	// ───────────────────────────── Homes ─────────────────────────────

	/// <summary>The home folder of account <paramref name="user"/> (<c>/home/&lt;user&gt;</c>), made if missing; the root
	/// as a fallback.</summary>
	public FsNode HomeOf( string user )
	{
		if ( string.IsNullOrEmpty( user ) ) return Root;
		var home = Resolve( "/home/" + user, Root );
		return home is { IsDir: true } ? home : Root;
	}

	// ───────────────────────────── Permissions ─────────────────────────────

	/// <summary>May <paramref name="user"/> read / list / run <paramref name="node"/>? Public nodes and your own.</summary>
	public static bool CanRead( FsNode node, string user ) =>
		node is not null && (node.Public || node.Owner == user || user == Root_);

	/// <summary>May <paramref name="user"/> make or move a child into folder <paramref name="dir"/>? Only in a folder you
	/// own (so nobody writes into / or /apps).</summary>
	public static bool CanWriteInto( FsNode dir, string user ) =>
		dir is { IsDir: true } && (dir.Owner == user || user == Root_);

	/// <summary>May <paramref name="user"/> delete <paramref name="node"/>? Only nodes you own, so the system's default
	/// apps (owned by root) stay put while programs you installed can go.</summary>
	public static bool CanDelete( FsNode node, string user ) =>
		node is not null && (node.Owner == user || user == Root_);

	// ───────────────────────────── Names ─────────────────────────────

	/// <summary>Why <paramref name="name"/> can't be a file name, or null.</summary>
	public static string BadName( string name )
	{
		if ( string.IsNullOrEmpty( name ) || name is "." or ".." ) return "invalid name";
		if ( name.Length > MaxNameLength ) return "file name too long";
		foreach ( var ch in name )
			if ( !(char.IsLetterOrDigit( ch ) || ch is '.' or '_' or '-') ) return "only letters, digits, '.', '_' and '-' allowed";
		return null;
	}

	// ───────────────────────────── Paths ─────────────────────────────

	/// <summary>The node at <paramref name="path"/> (absolute, ~, or relative to <paramref name="cwd"/>), or null.
	/// <paramref name="home"/> is where <c>~</c> points (the logged-in account's home).</summary>
	public FsNode Resolve( string path, FsNode cwd, FsNode home = null )
	{
		if ( string.IsNullOrEmpty( path ) ) return cwd;
		home ??= Root;
		FsNode at = cwd;
		if ( path.StartsWith( '/' ) ) at = Root;
		else if ( path == "~" || path.StartsWith( "~/" ) ) { at = home; path = path.Length == 1 ? "" : path[2..]; }

		foreach ( var part in path.Split( '/', StringSplitOptions.RemoveEmptyEntries ) )
		{
			if ( part == "." ) continue;
			if ( part == ".." ) { at = at.Parent ?? at; continue; }
			if ( !at.IsDir || !at.Children.TryGetValue( part, out var next ) ) return null;
			at = next;
		}
		return at;
	}

	/// <summary>Split <paramref name="path"/> into its existing parent folder and last name (for making a new file).</summary>
	public (FsNode Dir, string Name) ResolveParent( string path, FsNode cwd, FsNode home = null )
	{
		path = path.TrimEnd( '/' );
		int slash = path.LastIndexOf( '/' );
		if ( slash < 0 && !(path is "~" || path.StartsWith( "~/" )) ) return (cwd, path);
		if ( slash < 0 ) return (home ?? Root, path);   // "~foo" → home
		var dirPath = slash == 0 ? "/" : path[..slash];
		return (Resolve( dirPath, cwd, home ), path[(slash + 1)..]);
	}

	/// <summary>How the prompt shows a folder: "~" for <paramref name="home"/>, "~/apps" under it, the full path elsewhere.</summary>
	public string Display( FsNode dir, FsNode home )
	{
		home ??= Root;
		if ( dir == home ) return "~";
		var p = dir.Path;
		var h = home.Path;
		if ( h == "/" ) return p;
		return p.StartsWith( h + "/" ) ? "~" + p[h.Length..] : p;
	}
}
