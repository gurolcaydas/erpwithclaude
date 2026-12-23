namespace Erp.Api.Data;

/// <summary>The accounts of the uniform chart (Tekdüzen Hesap Planı) that a manufacturer needs. More can be added on the screen.</summary>
public static class ChartOfAccounts
{
    public static LedgerAccount[] Start => [.. Rows.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('|')).Select(r => new LedgerAccount { Id = int.Parse(r[0]), Code = r[0], Name = r[1], NameEn = r[2] })];

    private const string Rows = """
        100|Kasa|Cash
        101|Alınan Çekler|Cheques received
        102|Bankalar|Banks
        103|Verilen Çekler ve Ödeme Emirleri (-)|Cheques given and payment orders (-)
        108|Diğer Hazır Değerler|Other liquid assets
        120|Alıcılar|Customers
        121|Alacak Senetleri|Notes receivable
        126|Verilen Depozito ve Teminatlar|Deposits given
        128|Şüpheli Ticari Alacaklar|Doubtful trade receivables
        129|Şüpheli Ticari Alacaklar Karşılığı (-)|Provision for doubtful receivables (-)
        131|Ortaklardan Alacaklar|Due from shareholders
        136|Diğer Çeşitli Alacaklar|Other receivables
        150|İlk Madde ve Malzeme|Raw materials
        151|Yarı Mamuller - Üretim|Work in progress
        152|Mamuller|Finished goods
        153|Ticari Mallar|Merchandise
        157|Diğer Stoklar|Other stock
        159|Verilen Sipariş Avansları|Advances given to suppliers
        180|Gelecek Aylara Ait Giderler|Prepaid expenses
        190|Devreden KDV|VAT carried forward
        191|İndirilecek KDV|Deductible VAT
        193|Peşin Ödenen Vergiler ve Fonlar|Prepaid taxes
        195|İş Avansları|Work advances
        196|Personel Avansları|Employee advances
        197|Sayım ve Tesellüm Noksanları|Count shortages
        250|Arazi ve Arsalar|Land
        252|Binalar|Buildings
        253|Tesis, Makine ve Cihazlar|Plant and machinery
        254|Taşıtlar|Vehicles
        255|Demirbaşlar|Furniture and fixtures
        257|Birikmiş Amortismanlar (-)|Accumulated depreciation (-)
        260|Haklar|Rights
        268|Birikmiş Amortismanlar (-)|Accumulated amortisation (-)
        280|Gelecek Yıllara Ait Giderler|Expenses of later years
        300|Banka Kredileri|Bank loans
        309|Diğer Mali Borçlar|Other financial liabilities
        320|Satıcılar|Suppliers
        321|Borç Senetleri|Notes payable
        326|Alınan Depozito ve Teminatlar|Deposits received
        331|Ortaklara Borçlar|Due to shareholders
        335|Personele Borçlar|Due to employees
        336|Diğer Çeşitli Borçlar|Other payables
        340|Alınan Sipariş Avansları|Advances received from customers
        360|Ödenecek Vergi ve Fonlar|Taxes payable
        361|Ödenecek Sosyal Güvenlik Kesintileri|Social security payable
        368|Vadesi Geçmiş Ertelenmiş veya Taksitlendirilmiş Vergi ve Diğer Yükümlülükler|Overdue or deferred taxes
        370|Dönem Kârı Vergi ve Diğer Yasal Yükümlülük Karşılıkları|Provision for tax on profit
        371|Dönem Kârının Peşin Ödenen Vergi ve Diğer Yükümlülükleri (-)|Prepaid tax on profit (-)
        372|Kıdem Tazminatı Karşılığı|Provision for severance pay
        380|Gelecek Aylara Ait Gelirler|Deferred income
        391|Hesaplanan KDV|VAT charged
        397|Sayım ve Tesellüm Fazlaları|Count surpluses
        400|Banka Kredileri (uzun vadeli)|Bank loans (long term)
        472|Kıdem Tazminatı Karşılığı (uzun vadeli)|Provision for severance pay (long term)
        500|Sermaye|Capital
        501|Ödenmemiş Sermaye (-)|Unpaid capital (-)
        540|Yasal Yedekler|Legal reserves
        570|Geçmiş Yıllar Kârları|Profits of earlier years
        580|Geçmiş Yıllar Zararları (-)|Losses of earlier years (-)
        590|Dönem Net Kârı|Net profit of the year
        591|Dönem Net Zararı (-)|Net loss of the year (-)
        600|Yurt İçi Satışlar|Domestic sales
        601|Yurt Dışı Satışlar|Export sales
        602|Diğer Gelirler|Other revenue
        610|Satıştan İadeler (-)|Sales returns (-)
        611|Satış İskontoları (-)|Sales discounts (-)
        612|Diğer İndirimler (-)|Other deductions (-)
        620|Satılan Mamuller Maliyeti (-)|Cost of products sold (-)
        621|Satılan Ticari Mallar Maliyeti (-)|Cost of merchandise sold (-)
        622|Satılan Hizmet Maliyeti (-)|Cost of services sold (-)
        623|Diğer Satışların Maliyeti (-)|Cost of other sales (-)
        630|Araştırma ve Geliştirme Giderleri (-)|Research and development (-)
        631|Pazarlama, Satış ve Dağıtım Giderleri (-)|Marketing, sales and distribution (-)
        632|Genel Yönetim Giderleri (-)|General administration (-)
        642|Faiz Gelirleri|Interest income
        646|Kambiyo Kârları|Exchange gains
        649|Diğer Olağan Gelir ve Kârlar|Other ordinary income
        654|Karşılık Giderleri (-)|Provision expenses (-)
        656|Kambiyo Zararları (-)|Exchange losses (-)
        659|Diğer Olağan Gider ve Zararlar (-)|Other ordinary expenses (-)
        660|Kısa Vadeli Borçlanma Giderleri (-)|Short-term borrowing costs (-)
        661|Uzun Vadeli Borçlanma Giderleri (-)|Long-term borrowing costs (-)
        679|Diğer Olağandışı Gelir ve Kârlar|Other extraordinary income
        689|Diğer Olağandışı Gider ve Zararlar (-)|Other extraordinary expenses (-)
        690|Dönem Kârı veya Zararı|Profit or loss of the year
        691|Dönem Kârı Vergi ve Diğer Yasal Yükümlülük Karşılıkları (-)|Tax on profit (-)
        692|Dönem Net Kârı veya Zararı|Net profit or loss of the year
        710|Direkt İlk Madde ve Malzeme Giderleri|Direct materials
        711|Direkt İlk Madde ve Malzeme Yansıtma|Direct materials reflected
        720|Direkt İşçilik Giderleri|Direct labour
        721|Direkt İşçilik Giderleri Yansıtma|Direct labour reflected
        730|Genel Üretim Giderleri|Production overhead
        731|Genel Üretim Giderleri Yansıtma|Production overhead reflected
        740|Hizmet Üretim Maliyeti|Cost of services
        741|Hizmet Üretim Maliyeti Yansıtma|Cost of services reflected
        750|Araştırma ve Geliştirme Giderleri|Research and development
        751|Araştırma ve Geliştirme Giderleri Yansıtma|Research and development reflected
        760|Pazarlama, Satış ve Dağıtım Giderleri|Marketing, sales and distribution
        761|Pazarlama, Satış ve Dağıtım Giderleri Yansıtma|Marketing, sales and distribution reflected
        770|Genel Yönetim Giderleri|General administration
        771|Genel Yönetim Giderleri Yansıtma|General administration reflected
        780|Finansman Giderleri|Financing expenses
        781|Finansman Giderleri Yansıtma|Financing expenses reflected
        """;
}
