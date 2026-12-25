using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// --- Состояние игры в памяти ---
var moves = new List<string> { "Rock", "Paper", "Scissors" };

var niceNames = new List<string>
{
	"Osiris", "Fire", "Borg", "Nova", "Vortex", "Titan", "Echo",
	"Zenith", "Nebula", "Rune", "Kraken", "Phoenix", "Hydra",
	"Onyx", "Quasar", "Aether", "Blaze", "Frost", "Shadow", "Storm"
};

var random = new Random();

// Незавершённый раунд (commit)
string? pendingCompMove = null;
string? pendingKeyHex = null;
string? pendingHmac = null;

string ComputeHmac(string keyHex, string message)
{
	byte[] keyBytes = Convert.FromHexString(keyHex);
	byte[] msgBytes = Encoding.UTF8.GetBytes(message);
	byte[] hash = HMACSHA256.HashData(keyBytes, msgBytes);
	return Convert.ToHexString(hash).ToLowerInvariant();
}

string DetermineResult(string userMove, string compMove)
{
	int n = moves.Count;
	int userIdx = moves.IndexOf(userMove);
	int compIdx = moves.IndexOf(compMove);

	if (userIdx == -1 || compIdx == -1)
		return "InvalidMove";

	if (userIdx == compIdx)
		return "Draw";

	int diff = (userIdx - compIdx + n) % n;
	return diff <= (n - 1) / 2 ? "Win" : "Lose";
}

// 1. Получить ходы
app.MapGet("/api/moves", () => Results.Ok(new { moves, count = moves.Count, isOdd = moves.Count % 2 != 0 }));

// 2. Добавить случайный ход
app.MapPost("/api/moves/add", () =>
{
	var available = niceNames.Where(n => !moves.Contains(n)).ToList();
	string newMove = available.Count > 0
		? available[random.Next(available.Count)]
		: $"Move_{moves.Count + 1}";

	moves.Add(newMove);
	pendingCompMove = null; // сбрасываем незавершённый раунд при смене настроек
	return Results.Ok(new { moves, added = newMove, count = moves.Count, isOdd = moves.Count % 2 != 0 });
});

// 3. Переименовать ход
app.MapPost("/api/moves/rename", (RenameRequest req) =>
{
	string? oldName = req.OldName?.Trim();
	string? newName = req.NewName?.Trim();

	if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
		return Results.BadRequest("Имена не могут быть пустыми");

	int idx = moves.IndexOf(oldName);
	if (idx == -1)
		return Results.NotFound("Ход не найден");

	if (moves.Contains(newName) && oldName != newName)
		return Results.BadRequest("Ход с таким именем уже есть");

	moves[idx] = newName;
	pendingCompMove = null;
	return Results.Ok(new { moves });
});

// 4. Удалить ход (только если останется >= 3)
app.MapPost("/api/moves/remove", (RemoveRequest req) =>
{
	if (moves.Count <= 3)
	{
		return Results.BadRequest("Нельзя удалить: ходов должно остаться минимум 3");
	}

	if (!moves.Remove(req.Name))
	{
		return Results.NotFound("Ход не найден");
	}

	pendingCompMove = null;
	return Results.Ok(new { moves, count = moves.Count, isOdd = moves.Count % 2 != 0 });
});

// 5. Изменить порядок (drag-and-drop)
app.MapPost("/api/moves/reorder", (ReorderRequest req) =>
{
	if (req.Moves == null || req.Moves.Count < 3)
	{
		return Results.BadRequest("Минимум 3 хода");
	}

	if (req.Moves.Count != moves.Count ||
		req.Moves.Distinct().Count() != moves.Count ||
		!req.Moves.All(m => moves.Contains(m)))
	{
		return Results.BadRequest("Новый порядок должен содержать те же ходы");
	}

	moves = req.Moves;
	pendingCompMove = null;
	return Results.Ok(new { moves, count = moves.Count, isOdd = moves.Count % 2 != 0 });
});

// 6. Начать раунд (компьютер делает commit)
app.MapPost("/api/game/start", () =>
{
	if (moves.Count < 3 || moves.Count % 2 == 0)
	{
		return Results.BadRequest("Для игры нужно нечётное число ходов >= 3");
	}

	pendingCompMove = moves[random.Next(moves.Count)];
	byte[] keyBytes = RandomNumberGenerator.GetBytes(32);
	pendingKeyHex = Convert.ToHexString(keyBytes).ToLowerInvariant();
	pendingHmac = ComputeHmac(pendingKeyHex, pendingCompMove);

	return Results.Ok(new { hmac = pendingHmac, moves });
});

// 7. Ход игрока (reveal)
app.MapPost("/api/game/play", (PlayRequest req) =>
{
	if (pendingCompMove == null || pendingKeyHex == null || pendingHmac == null)
	{
		return Results.BadRequest("Сначала начните раунд (/api/game/start)");
	}

	if (!moves.Contains(req.UserMove))
	{
		return Results.BadRequest("Такого хода нет в настройках");
	}

	string result = DetermineResult(req.UserMove, pendingCompMove);
	var response = new
	{
		userMove = req.UserMove,
		compMove = pendingCompMove,
		result,
		key = pendingKeyHex,
		hmac = pendingHmac
	};

	pendingCompMove = null;
	pendingKeyHex = null;
	pendingHmac = null;

	return Results.Ok(response);
});

// Статика
app.UseDefaultFiles();
app.UseStaticFiles();

app.Run();

record RenameRequest(string OldName, string NewName);
record RemoveRequest(string Name);
record ReorderRequest(List<string> Moves);
record PlayRequest(string UserMove);