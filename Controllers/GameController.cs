using BowlingApp.API.Data;
using BowlingApp.API.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BowlingApp.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class GameController : ControllerBase
    {
        private readonly BowlingContext _context;

        public GameController(BowlingContext context)
        {
            _context = context;
        }

        // POST: api/Game
        // Create a new game with players
        [HttpPost]
        public async Task<ActionResult<Game>> CreateGame([FromBody] List<string> playerNames)
        {
            if (playerNames == null || playerNames.Count == 0)
            {
                return BadRequest("At least one player name is required.");
            }

            var game = new Game
            {
                DatePlayed = DateTime.Now,
                IsFinished = false
            };

            foreach (var name in playerNames)
            {
                var player = new Player { Name = name };
                // Initialize 10 empty frames for each player
                for (int i = 1; i <= 10; i++)
                {
                    player.Frames.Add(new Frame { FrameNumber = i });
                }
                game.Players.Add(player);
            }

            _context.Games.Add(game);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetGame), new { id = game.Id }, game);
        }

        // GET: api/Game/5
        // Get game details and current scores
        [HttpGet("{id}")]
        public async Task<ActionResult<Game>> GetGame(int id)
        {
            var game = await _context.Games
                .Include(g => g.Players)
                    .ThenInclude(p => p.Frames.OrderBy(f => f.FrameNumber))
                .FirstOrDefaultAsync(g => g.Id == id);

            if (game == null)
            {
                return NotFound();
            }

            return game;
        }

        // POST: api/Game/5/roll
        // Record a roll for a specific player
        [HttpPost("{gameId}/roll")]
        public async Task<IActionResult> Roll(int gameId, [FromBody] RollRequest request)
        {
            var game = await _context.Games
                .Include(g => g.Players)
                    .ThenInclude(p => p.Frames.OrderBy(f => f.FrameNumber))
                .FirstOrDefaultAsync(g => g.Id == gameId);

            if (game == null)
            {
                return NotFound("Game not found.");
            }

            var player = game.Players.FirstOrDefault(p => p.Id == request.PlayerId);
            if (player == null)
            {
                return NotFound("Player not found.");
            }

            var frames = player.Frames.OrderBy(f => f.FrameNumber).ToList();
            var currentFrame = GetCurrentFrame(frames);

            if (currentFrame == null)
            {
                return BadRequest("Game is already finished for this player.");
            }

            // Record the roll
            RecordRoll(currentFrame, request.Pins);

            // Calculate scores for all frames
            CalculateScores(frames);

            // Check if game is finished
            game.IsFinished = CheckGameFinished(game);

            await _context.SaveChangesAsync();

            return Ok();
        }

        private Frame? GetCurrentFrame(List<Frame> frames)
        {
            foreach (var frame in frames)
            {
                if (!IsFrameComplete(frame))
                {
                    return frame;
                }
            }
            return null; // All frames complete
        }

        private bool IsFrameComplete(Frame frame)
        {
            if (frame.FrameNumber < 10)
            {
                // Frames 1-9: Complete if strike OR both rolls made
                if (frame.Roll1 == 10) return true; // Strike
                if (frame.Roll1.HasValue && frame.Roll2.HasValue) return true;
                return false;
            }
            else
            {
                // Frame 10: Special rules
                if (!frame.Roll1.HasValue) return false;
                if (!frame.Roll2.HasValue) return false;

                // If strike or spare in 10th, need Roll3
                bool isStrike = frame.Roll1 == 10;
                bool isSpare = (frame.Roll1 + frame.Roll2) == 10;

                if (isStrike || isSpare)
                {
                    return frame.Roll3.HasValue;
                }
                return true; // Open frame, only need 2 rolls
            }
        }

        private void RecordRoll(Frame frame, int pins)
        {
            if (!frame.Roll1.HasValue)
            {
                frame.Roll1 = pins;
            }
            else if (!frame.Roll2.HasValue)
            {
                frame.Roll2 = pins;
            }
            else if (frame.FrameNumber == 10 && !frame.Roll3.HasValue)
            {
                frame.Roll3 = pins;
            }
        }

        private void CalculateScores(List<Frame> frames)
        {
            int runningScore = 0;

            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                int? frameScore = CalculateFrameScore(frames, i);

                if (frameScore.HasValue)
                {
                    runningScore += frameScore.Value;
                    frame.Score = runningScore;
                }
                else
                {
                    frame.Score = null; // Can't calculate yet (waiting for bonus rolls)
                }
            }
        }

        private int? CalculateFrameScore(List<Frame> frames, int frameIndex)
        {
            var frame = frames[frameIndex];

            if (!frame.Roll1.HasValue)
            {
                return null;
            }

            if (frameIndex < 9) // Frames 1-9
            {
                bool isStrike = frame.Roll1 == 10;
                bool isSpare = !isStrike && frame.Roll1.HasValue && frame.Roll2.HasValue && (frame.Roll1 + frame.Roll2) == 10;

                if (isStrike)
                {
                    // Need next 2 rolls
                    var nextRolls = GetNextRolls(frames, frameIndex, 2);
                    if (nextRolls.Count < 2) return null;
                    return 10 + nextRolls[0] + nextRolls[1];
                }
                else if (isSpare)
                {
                    // Need next 1 roll
                    var nextRolls = GetNextRolls(frames, frameIndex, 1);
                    if (nextRolls.Count < 1) return null;
                    return 10 + nextRolls[0];
                }
                else
                {
                    // Open frame
                    if (!frame.Roll2.HasValue) return null;
                    return frame.Roll1.Value + frame.Roll2.Value;
                }
            }
            else // Frame 10
            {
                if (!frame.Roll1.HasValue) return null;
                if (!frame.Roll2.HasValue) return null;

                bool isStrike = frame.Roll1 == 10;
                bool isSpare = !isStrike && (frame.Roll1 + frame.Roll2) == 10;

                if (isStrike || isSpare)
                {
                    if (!frame.Roll3.HasValue) return null;
                    return frame.Roll1.Value + frame.Roll2.Value + frame.Roll3.Value;
                }
                else
                {
                    return frame.Roll1.Value + frame.Roll2.Value;
                }
            }
        }

        private List<int> GetNextRolls(List<Frame> frames, int currentFrameIndex, int count)
        {
            var rolls = new List<int>();

            for (int i = currentFrameIndex + 1; i < frames.Count && rolls.Count < count; i++)
            {
                var frame = frames[i];

                if (frame.Roll1.HasValue)
                {
                    rolls.Add(frame.Roll1.Value);
                }
                if (rolls.Count < count && frame.Roll2.HasValue)
                {
                    rolls.Add(frame.Roll2.Value);
                }
                if (rolls.Count < count && frame.Roll3.HasValue)
                {
                    rolls.Add(frame.Roll3.Value);
                }
            }

            return rolls;
        }

        private bool CheckGameFinished(Game game)
        {
            foreach (var player in game.Players)
            {
                var frames = player.Frames.OrderBy(f => f.FrameNumber).ToList();
                var lastFrame = frames.LastOrDefault();

                if (lastFrame == null || !IsFrameComplete(lastFrame))
                {
                    return false;
                }
            }
            return true;
        }
    }

    public class RollRequest
    {
        public int PlayerId { get; set; }
        public int Pins { get; set; }
    }
}
