#ifndef CFL_APPRENTICE_TLB
#define CFL_APPRENTICE_TLB "C:/Program Files/Autodesk/Inventor 2022/Bin/RxApprentice.tlb"
#endif
#import CFL_APPRENTICE_TLB raw_interfaces_only, rename_namespace("Inventor"), named_guids
#include <comdef.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <iomanip>
#include <algorithm>

static _variant_t call(IDispatch* obj, const wchar_t* member, WORD flags, _variant_t arg = {}) {
    DISPID id;
    LPOLESTR name = const_cast<wchar_t*>(member);
    _com_util::CheckError(obj->GetIDsOfNames(IID_NULL, &name, 1, LOCALE_USER_DEFAULT, &id));
    DISPID put = DISPID_PROPERTYPUT;
    DISPPARAMS args{arg.vt == VT_EMPTY ? nullptr : &arg, flags == DISPATCH_PROPERTYPUT ? &put : nullptr,
        arg.vt == VT_EMPTY ? 0u : 1u, flags == DISPATCH_PROPERTYPUT ? 1u : 0u};
    _variant_t result;
    _com_util::CheckError(obj->Invoke(id, IID_NULL, LOCALE_USER_DEFAULT, flags, &args, &result, nullptr, nullptr));
    return result;
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 3) {
        std::wcerr << L"Usage: read-saved-solid <part.ipt> <output.obj>\n";
        return 2;
    }
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 1;
    int code = 0;
    try {
        using namespace Inventor;
        ApprenticeServerPtr reader;
        _com_util::CheckError(reader.CreateInstance(CLSID_ApprenticeServerComponent));
        call(reader, L"DisplayAffinity", DISPATCH_PROPERTYPUT, _variant_t(true));
        auto doc = call(reader, L"Open", DISPATCH_METHOD, _variant_t(argv[1]));
        auto def = call(doc.pdispVal, L"ComponentDefinition", DISPATCH_PROPERTYGET);
        auto bodies = call(def.pdispVal, L"SurfaceBodies", DISPATCH_PROPERTYGET);
        long count = call(bodies.pdispVal, L"Count", DISPATCH_PROPERTYGET);
        std::ofstream output{std::filesystem::path(argv[2])};
        output << std::setprecision(12);
        unsigned long offset = 0;
        for (long i = 1; i <= count; ++i) {
            auto body = call(bodies.pdispVal, L"Item", DISPATCH_PROPERTYGET, _variant_t(i));
            if (!static_cast<bool>(call(body.pdispVal, L"IsSolid", DISPATCH_PROPERTYGET))) continue;
            // The 2022 managed interop cannot marshal the Apprentice facet arrays.
            IRxFacetsPtr facets;
            _com_util::CheckError(body.pdispVal->QueryInterface(__uuidof(IRxFacets), reinterpret_cast<void**>(&facets)));
            unsigned long tolCount = 0, vertexCount = 0, triangleCount = 0, *indices = nullptr;
            double* tol = nullptr;
            float *vertices = nullptr, *normals = nullptr;
            _com_util::CheckError(facets->GetExistingTolerances(&tolCount, &tol));
            if (!tolCount || !tol) throw std::runtime_error("no saved tolerances");
            _com_util::CheckError(facets->GetExistingFacets(*std::min_element(tol, tol+tolCount), &vertexCount,
                &vertices, &normals, &triangleCount, &indices));
            if (!vertexCount || !triangleCount || !vertices || !normals || !indices) throw std::runtime_error("no saved solid mesh");
            const auto minmax = std::minmax_element(indices, indices+triangleCount*3);
            std::cout << "vertices=" << vertexCount << " triangles=" << triangleCount << " indices=" << *minmax.first << ".." << *minmax.second << '\n';
            if (*minmax.first != 0 || *minmax.second != vertexCount-1) throw std::runtime_error("unexpected native index range");
            for (unsigned long j = 0; j < vertexCount*3; j += 3) {
                output << "v " << vertices[j]/100.0 << ' ' << vertices[j+1]/100.0 << ' ' << vertices[j+2]/100.0 << '\n';
                output << "vn " << normals[j] << ' ' << normals[j+1] << ' ' << normals[j+2] << '\n';
            }
            for (unsigned long j = 0; j < triangleCount*3; j += 3) {
                output << "f";
                for (unsigned k = 0; k < 3; ++k) {
                    const auto index = indices[j+k] + offset + 1;
                    output << ' ' << index << "//" << index;
                }
                output << '\n';
            }
            offset += vertexCount;
        }
        if (!offset || !output.good()) throw std::runtime_error("no geometry written");
        call(reader, L"Close", DISPATCH_METHOD);
    } catch (const _com_error& error) {
        std::wcerr << L"COM: " << std::hex << error.Error() << L" " << error.ErrorMessage() << L'\n';
        code = 1;
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        code = 1;
    }
    CoUninitialize();
    return code;
}
