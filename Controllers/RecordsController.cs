using Microsoft.AspNetCore.Mvc;
using Aviato.Data;
using System.Linq;

namespace Aviato.Controllers
{
    public class RecordsController : Controller
    {
        private readonly AppDbContext _context;

        public RecordsController(AppDbContext context)
        {
            _context = context;
        }

        // GET: /Records/Index
        // Para accesar: https://localhost:####/Records/Index
        // Muestra todos los registros de canciones almacenados en la base de datos
        public IActionResult Index()
        {
            var records = _context.SongRecords
                .OrderByDescending(r => r.RetrievedAt)
                .ToList();

            // Mostrar directamente como texto para probar
            var output = string.Join("\n", records.Select(r =>
                $"{r.Id}. {r.UserName} - {r.SongName} ({r.Artists}) [{r.RetrievedAt}]"
            ));

            return Content(output, "text/plain");
        }
    }
}
