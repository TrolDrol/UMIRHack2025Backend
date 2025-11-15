using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UPDInventory.Core.Entities;
using UPDInventory.Core.Enums;
using UPDInventory.Core.Interfaces;
using UPDInventory.Core.Data;
using UPDInventory.Core.DTOs;
using System.Security.Claims;

namespace UPDInventory.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class DocumentsController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IOrganizationService _organizationService;

        public DocumentsController(AppDbContext context, IOrganizationService organizationService)
        {
            _context = context;
            _organizationService = organizationService;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Document>>> GetDocuments([FromQuery] int? organizationId, [FromQuery] DocumentType? type)
        {
            var userId = GetUserIdFromClaims();
            if (!userId.HasValue)
                return Unauthorized();

            IQueryable<Document> query = _context.Documents
                .Include(d => d.Organization)
                .Include(d => d.SourceWarehouse)
                .Include(d => d.DestinationWarehouse)
                .Include(d => d.Items)
                    .ThenInclude(i => i.Product);

            // Фильтрация по организации
            if (organizationId.HasValue)
            {
                if (!await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, organizationId.Value))
                    return Forbid();

                query = query.Where(d => d.OrganizationId == organizationId.Value);
            }
            else
            {
                var userOrganizations = await _organizationService.GetUserOrganizationsAsync(userId.Value);
                var organizationIds = userOrganizations.Select(o => o.Id);
                query = query.Where(d => organizationIds.Contains(d.OrganizationId));
            }

            // Фильтрация по типу документа
            if (type.HasValue)
            {
                query = query.Where(d => d.Type == type.Value);
            }

            var documents = await query
                .OrderByDescending(d => d.CreatedAt)
                .ToListAsync();

            return Ok(documents);
        }

        [HttpGet("mobile")]
        public async Task<ActionResult<ApiResponse<List<DocumentResponse>>>> GetDocumentsForMobile(
            [FromQuery] int organizationId,
            [FromQuery] int warehouseId)
        {
            try
            {
                var userId = GetUserIdFromClaims();
                if (!userId.HasValue)
                    return Ok(ApiResponse<List<DocumentResponse>>.ErrorResponse("Неавторизованный доступ", "Пользователь не авторизован"));

                // Проверяем доступ к организации
                if (!await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, organizationId))
                    return Ok(ApiResponse<List<DocumentResponse>>.ErrorResponse("Доступ запрещен", "Нет доступа к организации"));

                // Проверяем что склад принадлежит организации
                var warehouse = await _context.Warehouses
                    .FirstOrDefaultAsync(w => w.Id == warehouseId && w.OrganizationId == organizationId);
                
                if (warehouse == null)
                    return Ok(ApiResponse<List<DocumentResponse>>.ErrorResponse("Склад не найден", "Склад не принадлежит указанной организации"));

                // Фильтруем документы по организации и складу + включаем Items и Product
                var documents = await _context.Documents
                    .Where(d => d.OrganizationId == organizationId && d.WarehouseId == warehouseId)
                    .Include(d => d.Items)
                        .ThenInclude(i => i.Product) // ← добавляем Product для каждого Item
                    .OrderByDescending(d => d.CreatedAt)
                    .Select(d => new DocumentResponse
                    {
                        Id = d.Id,
                        Type = d.Type.ToString(),
                        Number = d.Number,
                        Status = d.Status,
                        DateCreated = d.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ss"),
                        DocumentDate = d.DocumentDate.ToString("yyyy-MM-dd"),
                        OrganizationId = d.OrganizationId,
                        WarehouseId = d.WarehouseId ?? 0,
                        CreatedById = d.CreatedByUserId,
                        Items = d.Items.Select(i => new DocumentItemResponse
                        {
                            Id = i.Id,
                            DocumentId = i.DocumentId,
                            ProductId = i.ProductId,
                            QuantityExpected = (double)i.QuantityExpected,
                            QuantityActual = (double)i.QuantityActual,
                            Product = i.Product != null ? new ProductResponse
                            {
                                Id = i.Product.Id,
                                Name = i.Product.Name,
                                Barcode = i.Product.Barcode,
                                Description = i.Product.Description,
                                OrganizationId = i.Product.OrganizationId,
                                Unit = i.Product.Unit,
                                IsActive = i.Product.IsActive
                            } : null
                        }).ToList()
                    })
                    .ToListAsync();

                return Ok(ApiResponse<List<DocumentResponse>>.SuccessResponse(documents));
            }
            catch (Exception ex)
            {
                return Ok(ApiResponse<List<DocumentResponse>>.ErrorResponse("Внутренняя ошибка сервера", ex.Message));
            }
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Document>> GetDocument(int id)
        {
            var document = await _context.Documents
                .Include(d => d.Organization)
                .Include(d => d.SourceWarehouse)
                .Include(d => d.DestinationWarehouse)
                .Include(d => d.Items)
                    .ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(d => d.Id == id);

            if (document == null)
                return NotFound();

            var userId = GetUserIdFromClaims();
            if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                return Forbid();

            return Ok(document);
        }

        [HttpPost]
        public async Task<ActionResult<Document>> CreateDocument(DocumentCreateDto documentDto)
        {
            var userId = GetUserIdFromClaims();
            if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, documentDto.OrganizationId))
                return Forbid();

            // Проверяем доступ к складам (если указаны)
            if (documentDto.SourceWarehouseId.HasValue)
            {
                var sourceWarehouse = await _context.Warehouses.FindAsync(documentDto.SourceWarehouseId.Value);
                if (sourceWarehouse == null || sourceWarehouse.OrganizationId != documentDto.OrganizationId)
                    return BadRequest(new { message = "Исходный склад не найден или принадлежит другой организации" });
            }

            if (documentDto.DestinationWarehouseId.HasValue)
            {
                var destinationWarehouse = await _context.Warehouses.FindAsync(documentDto.DestinationWarehouseId.Value);
                if (destinationWarehouse == null || destinationWarehouse.OrganizationId != documentDto.OrganizationId)
                    return BadRequest(new { message = "Целевой склад не найден или принадлежит другой организации" });
            }

            // Создаем Document из DTO
            var document = new Document
            {
                Type = documentDto.Type,
                // ВРЕМЕННО: используем GUID вместо сгенерированного номера
                Number = Guid.NewGuid().ToString("N").Substring(0, 10).ToUpper(),
                // Number = string.IsNullOrEmpty(documentDto.Number) ? await GenerateDocumentNumberAsync(documentDto.OrganizationId, documentDto.Type) : documentDto.Number,
                Status = "draft",
                Comment = documentDto.Comment,
                DocumentDate = documentDto.DocumentDate,
                OrganizationId = documentDto.OrganizationId,
                SourceWarehouseId = documentDto.SourceWarehouseId,
                DestinationWarehouseId = documentDto.DestinationWarehouseId,
                WarehouseId = documentDto.WarehouseId,
                CreatedByUserId = userId.Value,
                CreatedAt = DateTime.UtcNow
            };

            _context.Documents.Add(document);
            await _context.SaveChangesAsync();

            // Загружаем связанные данные для ответа
            await _context.Entry(document)
                .Reference(d => d.Organization)
                .LoadAsync();
            await _context.Entry(document)
                .Reference(d => d.SourceWarehouse)
                .LoadAsync();
            await _context.Entry(document)
                .Reference(d => d.DestinationWarehouse)
                .LoadAsync();
            await _context.Entry(document)
                .Reference(d => d.Warehouse)
                .LoadAsync();
            await _context.Entry(document)
                .Reference(d => d.CreatedBy)
                .LoadAsync();

            return CreatedAtAction(nameof(GetDocument), new { id = document.Id }, document);
        }

        [HttpPost("mobile")]
        public async Task<ActionResult<ApiResponse<DocumentResponse>>> CreateDocumentMobile([FromBody] CreateDocumentRequest request)
        {
            var userId = GetUserIdFromClaims();
            if (!userId.HasValue)
                return Unauthorized(ApiResponse<DocumentResponse>.ErrorResponse("Неавторизованный доступ"));

            // Проверяем доступ к складу
            var warehouse = await _context.Warehouses.FindAsync(request.WarehouseId);
            if (warehouse == null)
                return BadRequest(ApiResponse<DocumentResponse>.ErrorResponse("Склад не найден"));

            if (!await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, warehouse.OrganizationId))
                return Forbid();

            // Преобразуем строковый тип в enum
            if (!Enum.TryParse<DocumentType>(request.Type, true, out var documentType))
            {
                return BadRequest(ApiResponse<DocumentResponse>.ErrorResponse("Недопустимый тип документа"));
            }

            // Создаем документ
            var document = new Document
            {
                Type = documentType,
                Number = await GenerateDocumentNumberAsync(warehouse.OrganizationId, documentType),
                Status = "draft",
                DocumentDate = DateTime.Parse(request.DocumentDate),
                OrganizationId = warehouse.OrganizationId,
                WarehouseId = request.WarehouseId,
                CreatedByUserId = userId.Value,
                CreatedAt = DateTime.UtcNow
            };

            _context.Documents.Add(document);
            await _context.SaveChangesAsync();

            // Загружаем связанные данные
            await _context.Entry(document)
                .Reference(d => d.Warehouse)
                .LoadAsync();

            // Возвращаем DTO
            var documentDto = new DocumentResponse
            {
                Id = document.Id,
                Type = document.Type.ToString(),
                Number = document.Number,
                Status = document.Status,
                DateCreated = document.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ss"),
                DocumentDate = document.DocumentDate.ToString("yyyy-MM-dd"),
                OrganizationId = document.OrganizationId,
                WarehouseId = document.WarehouseId ?? 0,
                CreatedById = document.CreatedByUserId,
                Warehouse = document.Warehouse != null ? new WarehouseDto
                {
                    Id = document.Warehouse.Id,
                    Name = document.Warehouse.Name,
                    Address = document.Warehouse.Address,
                    OrganizationId = document.Warehouse.OrganizationId,
                    IsActive = document.Warehouse.IsActive
                } : null
            };

            return Ok(ApiResponse<DocumentResponse>.SuccessResponse(documentDto, "Документ создан"));
        }

        [HttpPut("{documentId}")]
        public async Task<ActionResult<ApiResponse<Document>>> UpdateDocument(int documentId, [FromBody] Document document)
        {
            try
            {
                if (documentId != document.Id)
                    return BadRequest(ApiResponse<Document>.ErrorResponse("Несоответствие ID документа"));

                var existingDocument = await _context.Documents
                    .FirstOrDefaultAsync(d => d.Id == documentId);

                if (existingDocument == null)
                    return NotFound(ApiResponse<Document>.ErrorResponse("Документ не найден"));

                var userId = GetUserIdFromClaims();
                if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, existingDocument.OrganizationId))
                    return Ok(ApiResponse<Document>.ErrorResponse("Доступ запрещен", "Нет доступа к документу"));

                // Обновляем только основные поля
                existingDocument.Number = document.Number;
                existingDocument.Status = document.Status;
                existingDocument.Comment = document.Comment;
                existingDocument.DocumentDate = document.DocumentDate;
                existingDocument.SourceWarehouseId = document.SourceWarehouseId;
                existingDocument.DestinationWarehouseId = document.DestinationWarehouseId;
                existingDocument.WarehouseId = document.WarehouseId;

                await _context.SaveChangesAsync();

                // Возвращаем только обновленный документ без связанных данных
                var result = new Document
                {
                    Id = existingDocument.Id,
                    Type = existingDocument.Type,
                    Number = existingDocument.Number,
                    Status = existingDocument.Status,
                    Comment = existingDocument.Comment,
                    CreatedAt = existingDocument.CreatedAt,
                    DocumentDate = existingDocument.DocumentDate,
                    OrganizationId = existingDocument.OrganizationId,
                    SourceWarehouseId = existingDocument.SourceWarehouseId,
                    DestinationWarehouseId = existingDocument.DestinationWarehouseId,
                    WarehouseId = existingDocument.WarehouseId,
                    CreatedByUserId = existingDocument.CreatedByUserId
                    // Исключаем навигационные свойства: Organization, SourceWarehouse, DestinationWarehouse, Warehouse, CreatedBy, Items
                };

                return Ok(ApiResponse<Document>.SuccessResponse(result, "Документ успешно обновлен"));
            }
            catch (Exception ex)
            {
                return Ok(ApiResponse<Document>.ErrorResponse("Внутренняя ошибка сервера", ex.Message));
            }
        }

        [HttpPut("updateDocumentItems/{documentId}")]
        public async Task<ActionResult<ApiResponse>> UpdateDocumentItems(
            int documentId, 
            [FromBody] UpdateDocumentItemsRequest request)
        {
            try
            {
                using var transaction = await _context.Database.BeginTransactionAsync();
                
                var document = await _context.Documents
                    .Include(d => d.Items)
                    .FirstOrDefaultAsync(d => d.Id == documentId);

                if (document == null)
                    return NotFound(ApiResponse.ErrorResponse("Документ не найден"));

                var userId = GetUserIdFromClaims();
                if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                    return Ok(ApiResponse.ErrorResponse("Доступ запрещен", "Нет доступа к документу"));

                var createdProducts = new List<CreatedProductInfo>();
                var updatedItemsCount = 0;
                var addedItemsCount = 0;
                var removedItemsCount = 0;

                // 1. ОБНОВЛЯЕМ СУЩЕСТВУЮЩИЕ ПОЗИЦИИ
                if (request.Items != null)
                {
                    foreach (var itemDto in request.Items)
                    {
                        var existingItem = await _context.DocumentItems.FindAsync(itemDto.Id);
                        if (existingItem != null && existingItem.DocumentId == documentId)
                        {
                            existingItem.QuantityActual = (decimal)itemDto.QuantityActual;
                            existingItem.QuantityExpected = (decimal)itemDto.QuantityExpected;
                            updatedItemsCount++;
                        }
                    }
                }

                // 2. ДОБАВЛЯЕМ НОВЫЕ ПОЗИЦИИ (АВТОМАТИЧЕСКИ СОЗДАЕМ ТОВАРЫ ЕСЛИ НУЖНО)
                if (request.NewItems != null)
                {
                    foreach (var newItemDto in request.NewItems)
                    {
                        var product = await _context.Products.FindAsync(newItemDto.ProductId);
                        
                        // ЕСЛИ ТОВАРА НЕТ - СОЗДАЕМ АВТОМАТИЧЕСКИ С КОРРЕКТНЫМИ ДАННЫМИ
                        if (product == null || product.OrganizationId != document.OrganizationId)
                        {
                            product = new Product
                            {
                                Name = newItemDto.ProductName ?? $"Товар-{newItemDto.ProductId}",
                                Barcode = newItemDto.ProductBarcode ?? $"AUTO-{newItemDto.ProductId}-{DateTime.Now:yyyyMMddHHmmss}",
                                Description = newItemDto.ProductDescription,
                                Unit = newItemDto.Unit ?? "шт.",
                                OrganizationId = document.OrganizationId,
                                IsActive = true,
                                CreatedAt = DateTime.UtcNow
                            };
                            _context.Products.Add(product);
                            await _context.SaveChangesAsync(); // Сохраняем чтобы получить ID
                            
                            createdProducts.Add(new CreatedProductInfo
                            {
                                OriginalRequestedId = newItemDto.ProductId,
                                CreatedProductId = product.Id,
                                ProductName = product.Name,
                                ProductBarcode = product.Barcode,
                                ProductDescription = product.Description,
                                Unit = product.Unit
                            });
                        }

                        // СОЗДАЕМ ПОЗИЦИЮ С РЕАЛЬНЫМ ProductId
                        var newItem = new DocumentItem
                        {
                            DocumentId = documentId,
                            ProductId = product.Id,
                            QuantityExpected = (decimal)newItemDto.QuantityExpected,
                            QuantityActual = (decimal)newItemDto.QuantityActual,
                            CreatedAt = DateTime.UtcNow
                        };
                        _context.DocumentItems.Add(newItem);
                        addedItemsCount++;
                    }
                }

                // 3. УДАЛЯЕМ ПОЗИЦИИ
                if (request.RemovedItemIds != null)
                {
                    foreach (var removedItemId in request.RemovedItemIds)
                    {
                        var itemToRemove = await _context.DocumentItems.FindAsync(removedItemId);
                        if (itemToRemove != null && itemToRemove.DocumentId == documentId)
                        {
                            _context.DocumentItems.Remove(itemToRemove);
                            removedItemsCount++;
                        }
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                // 4. ЗАГРУЖАЕМ ОБНОВЛЕННЫЙ ДОКУМЕНТ ДЛЯ ОТВЕТА
                var updatedDocument = await _context.Documents
                    .Include(d => d.Items)
                    .ThenInclude(i => i.Product)
                    .FirstOrDefaultAsync(d => d.Id == documentId);


                // Формируем сообщение об успехе
                var message = $"Обновлено: {updatedItemsCount}, Добавлено: {addedItemsCount}, Удалено: {removedItemsCount}";
                if (createdProducts.Any())
                {
                    message += $". Создано товаров: {createdProducts.Count}";
                }

                return Ok(ApiResponse.SuccessResponse(message));
            }
            catch (Exception ex)
            {
                return Ok(ApiResponse.ErrorResponse("Ошибка при обновлении позиций", ex.Message));
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteDocument(int id)
        {
            var document = await _context.Documents.FindAsync(id);
            if (document == null)
                return NotFound();

            var userId = GetUserIdFromClaims();
            if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                return Forbid();

            _context.Documents.Remove(document);
            await _context.SaveChangesAsync();

            return NoContent();
        }

        [HttpPost("{documentId}/add-product")]
        public async Task<ActionResult<ApiResponse<DocumentItem>>> AddProductToDocument(int documentId, AddProductRequest request)
        {
            var document = await _context.Documents.FindAsync(documentId);
            if (document == null)
                return NotFound(ApiResponse<DocumentItem>.ErrorResponse("Документ не найден"));

            var userId = GetUserIdFromClaims();
            if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                return Forbid();

            // Ищем товар по штрих-коду в организации документа
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.OrganizationId == document.OrganizationId && p.Barcode == request.ProductBarcode);

            if (product == null)
            {
                return NotFound(ApiResponse<DocumentItem>.ErrorResponse("Товар с указанным штрих-кодом не найден в организации"));
            }

            // Проверяем, есть ли уже такая позиция в документе
            var existingItem = await _context.DocumentItems
                .FirstOrDefaultAsync(i => i.DocumentId == documentId && i.ProductId == product.Id);

            if (existingItem != null)
            {
                // Обновляем количество существующей позиции
                existingItem.QuantityActual += (decimal)request.Quantity;
                await _context.SaveChangesAsync();

                // Загружаем связанные данные
                await _context.Entry(existingItem)
                    .Reference(i => i.Product)
                    .LoadAsync();

                return Ok(ApiResponse<DocumentItem>.SuccessResponse(existingItem, "Количество товара обновлено"));
            }
            else
            {
                // Создаем новую позицию
                var newItem = new DocumentItem
                {
                    DocumentId = documentId,
                    ProductId = product.Id,
                    QuantityExpected = 0, // Для инвентаризации ожидаемое количество может быть 0
                    QuantityActual = (decimal)request.Quantity
                };

                _context.DocumentItems.Add(newItem);
                await _context.SaveChangesAsync();

                // Загружаем связанные данные
                await _context.Entry(newItem)
                    .Reference(i => i.Product)
                    .LoadAsync();

                return Ok(ApiResponse<DocumentItem>.SuccessResponse(newItem, "Товар добавлен в документ"));
            }
        }

        [HttpPut("{documentId}/status")]
        public async Task<ActionResult<ApiResponse<Document>>> UpdateDocumentStatus(int documentId, [FromBody] string status)
        {
            var document = await _context.Documents
                .Include(d => d.Organization)
                .Include(d => d.SourceWarehouse)
                .Include(d => d.DestinationWarehouse)
                .Include(d => d.Items)
                    .ThenInclude(i => i.Product)
                .FirstOrDefaultAsync(d => d.Id == documentId);

            if (document == null)
                return NotFound(ApiResponse<Document>.ErrorResponse("Документ не найден"));

            var userId = GetUserIdFromClaims();
            if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                return Forbid();

            // Проверяем допустимые статусы (строки, а не enum)
            var allowedStatuses = new[] { "draft", "in_progress", "completed", "cancelled" };
            
            if (allowedStatuses.Contains(status.ToLower()))
            {
                document.Status = status;
                await _context.SaveChangesAsync();
                return Ok(ApiResponse<Document>.SuccessResponse(document, "Статус документа обновлен"));
            }
            else
            {
                return BadRequest(ApiResponse<Document>.ErrorResponse("Недопустимый статус документа", 
                    $"Допустимые статусы: {string.Join(", ", allowedStatuses)}"));
            }
        }

        [HttpGet("{documentId}/missing-products")]
        public async Task<ActionResult<ApiResponse<List<MissingProductInfo>>>> GetMissingProducts(int documentId)
        {
            try
            {
                var document = await _context.Documents
                    .Include(d => d.Items)
                    .ThenInclude(i => i.Product)
                    .FirstOrDefaultAsync(d => d.Id == documentId);

                if (document == null)
                    return NotFound(ApiResponse<List<MissingProductInfo>>.ErrorResponse("Документ не найден"));

                var userId = GetUserIdFromClaims();
                if (!userId.HasValue || !await _organizationService.UserHasAccessToOrganizationAsync(userId.Value, document.OrganizationId))
                    return Ok(ApiResponse<List<MissingProductInfo>>.ErrorResponse("Доступ запрещен", "Нет доступа к документу"));

                // Находим позиции с несуществующими товарами
                var missingProducts = new List<MissingProductInfo>();
                
                foreach (var item in document.Items)
                {
                    // Проверяем существует ли товар
                    var product = await _context.Products.FindAsync(item.ProductId);
                    if (product == null)
                    {
                        missingProducts.Add(new MissingProductInfo
                        {
                            RequestedProductId = item.ProductId,
                            QuantityExpected = (double)item.QuantityExpected, // Явное преобразование decimal → double
                            QuantityActual = (double)item.QuantityActual,     // Явное преобразование decimal → double
                            DocumentItemId = item.Id
                        });
                    }
                }

                return Ok(ApiResponse<List<MissingProductInfo>>.SuccessResponse(missingProducts, 
                    missingProducts.Any() ? $"Найдено {missingProducts.Count} отсутствующих товаров" : "Все товары существуют в номенклатуре"));
            }
            catch (Exception ex)
            {
                return Ok(ApiResponse<List<MissingProductInfo>>.ErrorResponse("Внутренняя ошибка сервера", ex.Message));
            }
        }

        private int? GetUserIdFromClaims()
        {
            var userIdClaim = User.FindFirst("userId") ?? User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim != null && int.TryParse(userIdClaim.Value, out int userId))
            {
                return userId;
            }
            return null;
        }

        private async Task<string> GenerateDocumentNumberAsync(int organizationId, DocumentType type)
        {
            var prefix = type switch
            {
                DocumentType.Receipt => "ПРИХ",
                DocumentType.WriteOff => "СПИС", 
                DocumentType.Transfer => "ПЕР",
                DocumentType.Inventory => "ИНВ",
                _ => "ДОК"
            };

            var today = DateTime.UtcNow;
            var count = await _context.Documents
                .CountAsync(d => d.OrganizationId == organizationId && 
                                d.Type == type && 
                                d.CreatedAt.Year == today.Year &&
                                d.CreatedAt.Month == today.Month);

            return $"{prefix}-{today:yyyyMM}-{count + 1:000}";
        }
    }
    public class AddProductRequest
    {
        public int DocumentId { get; set; }
        public required string ProductBarcode { get; set; }
        public double Quantity { get; set; } = 1.0;
    }
}